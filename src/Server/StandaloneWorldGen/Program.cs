// Sovereign Engine
// Copyright (c) 2026 opticfluorine
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Sovereign.WorldGen;
using Sovereign.WorldGen.Caves;
using Sovereign.WorldGen.Output;

namespace Sovereign.StandaloneWorldGen;

/// <summary>
///     Command line wrapper around the world generator for offline development:
///     generate a plan into a staging directory, then inspect committed segments at
///     block resolution. Templates resolve to deterministic placeholder IDs so that
///     output is reproducible without a running server's template entity set.
/// </summary>
public static class Program
{
    /// <summary>
    ///     Entry point.
    /// </summary>
    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Usage();
            return 2;
        }

        try
        {
            return args[0] switch
            {
                "plan" => Plan(args.Skip(1).ToArray()),
                "inspect" => Inspect(args.Skip(1).ToArray()),
                "view" => View(args.Skip(1).ToArray()),
                "entrance" => Entrance(args.Skip(1).ToArray()),
                _ => Usage()
            };
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"error: {e.Message}");
            return 1;
        }
    }

    /// <summary>
    ///     Prints usage and returns the usage exit code.
    /// </summary>
    private static int Usage()
    {
        Console.Error.WriteLine("""
            usage:
              StandaloneWorldGen plan    --profile-dir DIR --profile NAME --seed N
                                         [--origin X,Y] [--world-size W,H] [--seam-margin]
                                         --out DIR
                                         [--max-dimension PX] [--no-anchor-overlay]
                                         [--entrances N]
              StandaloneWorldGen inspect --staging DIR --center X,Y --z MIN,MAX
                                         [--section XZ|YZ --at OFFSET] [--per-row N]
              StandaloneWorldGen view    --staging DIR --center X,Y
                                         [--z MIN,MAX] [--scale PX] [--time US]
                                         [--flip-y] [--client-data DIR] [--seed-sql PATH]
                                         [--out FILE]
              StandaloneWorldGen entrance --staging DIR [--entrance N] [--xray]
                                         [--scale PX] [--margin N] [--z MIN,MAX]
                                         [--out FILE]

            plan     runs the full pipeline and writes segments/, preview PNGs, and
                     plan.json to --out (created; must not already exist).
                     --world-size W,H marks the footprint as one tile of a larger
                     tiled world at --origin: terrain and climate fields are sampled in
                     world coordinates with a shared world-wide normalization range and
                     the edge margin applies only at the world border, so adjacent
                     footprints join seamlessly. The default is a single-tile world.
                     --seam-margin additionally applies the edge margin at the footprint's
                     own edges even where they are interior seams (each tile keeps its
                     own ocean frame; water channel at the seam).
                     The segments always register at --origin in world coordinates.
            inspect  renders, from a staging directory produced by plan or by the
                     server's /worldgen command: planes.png (a contact sheet whose
                     first tile is the top-down surface view, followed by horizontal
                     Z slices low to high) and section_XZ.png / section_YZ.png
                     (vertical cross-sections through the center).
                     --center is the world block coordinate of the centre of the
                     inspected 3x3 segment neighbourhood.
            view     renders the same 3x3 segment neighbourhood as the game's world
                     renderer draws it: the fixed 3/4 projection, real block tile
                     sprites resolved through the client's tile contexts, layer and
                     depth order, and translucent water over the bed beneath it.
                     --scale is output pixels per block (default 32, the game's tile
                     size); --time is the animation time in microseconds (default 0).
                     --flip-y mirrors the window in Y before rendering, giving the
                     image the top-down preview's orientation (top edge = low Y) with
                     the faces still drawn upright; the default is the client's own
                     fixed projection (+Y / north up-screen).
                     Client sprites load from --client-data (default: the repo's
                     src/Client/SovereignClient/Data); block template tile IDs come
                     from the server's seed migration (default: the repo's
                     src/Server/Persistence/Migrations/Full/Full_sqlite.sql).
            entrance renders one cave entrance run from its mouth on the hillside
                     down the entrance tube to the cavern it reaches, as an isometric
                     cutaway: the terrain surface dimmed as a heightfield, the carved
                     void bright on top (mouth green, tube amber, tube end purple,
                     other cave void blue). --entrance is the 1-based entrance index;
                     --xray draws the tube over the cavern void so it stays visible
                     (default 1); --scale is output pixels per block edge (default 6);
                     --margin is blocks of terrain context around the tube footprint
                     (default 12). Reads the caveEntrances recorded in plan.json.
            """);
        return 2;
    }

    // ---------------------------------------------------------------- plan

    /// <summary>
    ///     Runs the plan command.
    /// </summary>
    private static int Plan(string[] args)
    {
        var options = ParseOptions(args);
        var profileDir = Required(options, "profile-dir");
        var profileName = Required(options, "profile");
        var seed = ulong.Parse(Required(options, "seed"));
        var output = Path.GetFullPath(Required(options, "out"));

        var profile = new ProfileLoader(profileDir).Load(profileName);
        var issues = new ProfileValidator().Validate(profile);
        foreach (var issue in issues)
        {
            Console.WriteLine($"profile {issue.Severity.ToString().ToLowerInvariant()}: {issue.Message}");
        }

        if (issues.Any(i => i.Severity == ProfileValidationSeverity.Error))
        {
            Console.Error.WriteLine("error: profile has errors; aborting.");
            return 1;
        }

        var originX = 0;
        var originY = 0;
        if (options.TryGetValue("origin", out var originParts))
        {
            var parts = originParts.Split(',',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length != 2) throw new ArgumentException("--origin takes two numbers: X,Y");
            originX = int.Parse(parts[0]);
            originY = int.Parse(parts[1]);
        }

        WorldPlacement? placement = null;
        if (options.TryGetValue("world-size", out var worldParts))
        {
            var parts = worldParts.Split(',',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length != 2) throw new ArgumentException("--world-size takes two numbers: W,H");
            placement = new WorldPlacement(originX, originY, int.Parse(parts[0]),
                int.Parse(parts[1]), options.ContainsKey("seam-margin"), originX, originY);
        }
        else if (options.ContainsKey("seam-margin"))
        {
            Console.Error.WriteLine("error: --seam-margin requires --world-size.");
            return 1;
        }

        if (options.TryGetValue("max-dimension", out var maxDim))
        {
            profile.Preview ??= new PreviewOptions();
            profile.Preview.MaxDimension = int.Parse(maxDim);
        }

        if (options.ContainsKey("no-anchor-overlay"))
        {
            profile.Preview ??= new PreviewOptions();
            profile.Preview.ShowAnchorOverlay = false;
        }

        // Tuning override so a profile's entrance count can be varied without editing
        // the shipped JSON; the default is whatever the profile says.
        if (options.TryGetValue("entrances", out var entrancesText))
        {
            profile.Caves ??= new CaveOptions();
            profile.Caves.SurfaceEntrances = int.Parse(entrancesText);
        }

        if (Directory.Exists(output))
        {
            throw new IOException($"output directory already exists: {output}");
        }

        Directory.CreateDirectory(output);
        var resolved = PlaceholderTemplates.ForProfile(profile);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var plan = new WorldGenPipeline().Plan(profile, profileName, seed,
            originX, originY, Path.Combine(output, "preview.png"), output,
            resolved, phase => Console.Error.WriteLine($"  {phase}"), default, placement);
        watch.Stop();

        WriteManifest(output, plan, resolved);
        Console.WriteLine(plan.Statistics.Format());
        Console.WriteLine($"wall: {watch.ElapsedMilliseconds} ms");
        Console.WriteLine($"staging: {output}");
        return 0;
    }

    /// <summary>
    ///     Writes the plan manifest the inspector reads for template names and extents.
    /// </summary>
    private static void WriteManifest(string output, WorldGenPlan plan,
        WorldGenResolvedTemplates resolved)
    {
        var manifest = new
        {
            plan.Seed,
            plan.ProfileName,
            plan.OriginX,
            plan.OriginY,
            Placement = plan.Placement,
            Width = plan.Profile.Width,
            Height = plan.Profile.Height,
            MinZ = plan.Profile.BedrockZ,
            MaxZ = plan.Profile.SurfaceMaxZ,
            Templates = resolved.IdsByName,
            Statistics = plan.Statistics.Format(),
            CaveEntrances = plan.Caves?.Entrances.Select(e => new
            {
                e.EntranceX,
                e.EntranceY,
                e.SurfaceZ,
                e.HeadingX,
                e.HeadingY,
                e.ReachesCavern,
                e.EndFloorZ,
                Cells = e.Cells.Select(c => new { c.X, c.Y, c.FloorZ, c.Height }).ToList()
            }).ToList()
        };
        File.WriteAllText(Path.Combine(output, "plan.json"),
            JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
    }

    // ---------------------------------------------------------------- inspect

    /// <summary>
    ///     Runs the inspect command.
    /// </summary>
    private static int Inspect(string[] args)
    {
        var options = ParseOptions(args);
        var staging = Path.GetFullPath(Required(options, "staging"));
        var centerParts = Required(options, "center").Split(',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (centerParts.Length != 2) throw new ArgumentException("--center takes two numbers: X,Y");
        var centerX = int.Parse(centerParts[0]);
        var centerY = int.Parse(centerParts[1]);

        var (minZ, maxZ) = ZRange(options, staging);
        var perRow = options.TryGetValue("per-row", out var pr) ? int.Parse(pr) : 8;
        var names = LoadNames(staging);

        var renderer = new SegmentSliceRenderer();
        var planes = renderer.RenderPlanes(staging, names, centerX, centerY, minZ, maxZ);
        var surface = renderer.RenderSurface(staging, names, centerX, centerY, minZ, maxZ);

        // Tile 0 is the top-down surface view; the remaining tiles are the Z planes,
        // low to high, so the sheet reads as "surface, then the core sample beneath it".
        var tiles = new List<PreviewImage> { surface };
        tiles.AddRange(planes.Select(p => p.Image));
        var sheet = SegmentSliceRenderer.ContactSheet(tiles, perRow);
        var sheetPath = Path.Combine(staging, $"planes_{centerX}_{centerY}_{minZ}_{maxZ}.png");
        PngWriter.WritePng(sheetPath, sheet.Width, sheet.Height, sheet.Pixels);
        Console.WriteLine($"planes: {sheetPath} ({tiles.Count} tiles: surface view, then {planes.Count} Z slices low to high, {perRow} per row)");

        var offset = options.TryGetValue("at", out var at) ? int.Parse(at)
            : SegmentSliceRenderer.BlockSide / 2;
        var (originX, originY) = SegmentSliceRenderer.WindowOrigin(centerX, centerY);
        if (!options.TryGetValue("section", out var sectionArg) || sectionArg == "XZ")
        {
            var section = renderer.RenderSection(staging, names, centerX, centerY, SectionAxis.XZ,
                offset, minZ, maxZ);
            var path = Path.Combine(staging, $"section_XZ_y{originY + offset}_{centerX}_{centerY}.png");
            PngWriter.WritePng(path, section.Width, section.Height, section.Pixels);
            Console.WriteLine($"section XZ (fixed Y={originY + offset}): {path}");
        }

        if (!options.TryGetValue("section", out var sectionArg2) || sectionArg2 == "YZ")
        {
            var section = renderer.RenderSection(staging, names, centerX, centerY, SectionAxis.YZ,
                offset, minZ, maxZ);
            var path = Path.Combine(staging, $"section_YZ_x{originX + offset}_{centerX}_{centerY}.png");
            PngWriter.WritePng(path, section.Width, section.Height, section.Pixels);
            Console.WriteLine($"section YZ (fixed X={originX + offset}): {path}");
        }

        Legend(names);
        return 0;
    }

    // ---------------------------------------------------------------- view

    /// <summary>
    ///     Runs the view command: renders the 3x3 segment neighbourhood as the game's
    ///     world renderer draws it, using the client's own block tile sprites.
    /// </summary>
    private static int View(string[] args)
    {
        var options = ParseOptions(args);
        var staging = Path.GetFullPath(Required(options, "staging"));
        var centerParts = Required(options, "center").Split(',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (centerParts.Length != 2) throw new ArgumentException("--center takes two numbers: X,Y");
        var centerX = int.Parse(centerParts[0]);
        var centerY = int.Parse(centerParts[1]);

        var (minZ, maxZ) = ZRange(options, staging);
        var scale = options.TryGetValue("scale", out var scaleArg)
            ? int.Parse(scaleArg)
            : InGameViewRenderer.NativePixelsPerBlock;
        var time = options.TryGetValue("time", out var timeArg) ? ulong.Parse(timeArg) : 0UL;
        var clientData = options.TryGetValue("client-data", out var clientDataArg)
            ? Path.GetFullPath(clientDataArg)
            : LocateRepoPath(Path.Combine("src", "Client", "SovereignClient", "Data"), "--client-data");
        var seedSql = options.TryGetValue("seed-sql", out var seedSqlArg)
            ? Path.GetFullPath(seedSqlArg)
            : LocateRepoPath(Path.Combine("src", "Server", "Persistence", "Migrations", "Full",
                "Full_sqlite.sql"), "--seed-sql");

        var names = LoadNames(staging);
        var templates = BlockTemplateTable.LoadFromSeedSql(seedSql);
        var sprites = ClientSpriteCatalog.Load(clientData);
        var renderer = new InGameViewRenderer(sprites, templates, names, scale, time);
        var flipY = options.ContainsKey("flip-y");
        var view = renderer.Render(staging, centerX, centerY, minZ, maxZ, flipY);

        var path = options.TryGetValue("out", out var outArg)
            ? Path.GetFullPath(outArg)
            : Path.Combine(staging, $"view_{centerX}_{centerY}_{minZ}_{maxZ}.png");
        PngWriter.WritePng(path, view.Width, view.Height, view.Pixels, CompressionLevel.Optimal);
        Console.WriteLine(
            $"view: {path} ({view.Width}x{view.Height}, {scale} px/block, " +
            $"Z {minZ}..{maxZ}, {sprites.TileSpriteCount} tile sprites, " +
            $"{templates.Count} block templates; lighting omitted" +
            $"{(flipY ? "; Y mirrored (preview orientation)" : "")})");
        return 0;
    }

    // ---------------------------------------------------------------- entrance

    /// <summary>
    ///     Runs the entrance command: renders one cave entrance run as an isometric
    ///     cutaway from its mouth on the hillside down the tube to the cavern it reaches.
    /// </summary>
    private static int Entrance(string[] args)
    {
        var options = ParseOptions(args);
        var staging = Path.GetFullPath(Required(options, "staging"));
        var entrances = LoadCaveEntrances(staging);
        if (entrances.Count == 0)
        {
            throw new InvalidDataException(
                "plan.json carries no cave entrances; plan with caves.surfaceEntrances > 0.");
        }

        var index = options.TryGetValue("entrance", out var indexArg)
            ? int.Parse(indexArg)
            : 1;
        if (index < 1 || index > entrances.Count)
        {
            throw new ArgumentException(
                $"--entrance must be in 1..{entrances.Count} ({entrances.Count} entrances in the plan).");
        }

        var entrance = entrances[index - 1];
        var (minZ, maxZ) = ZRange(options, staging);
        var scale = options.TryGetValue("scale", out var scaleArg)
            ? int.Parse(scaleArg)
            : CaveEntranceIsoRenderer.DefaultScale;
        var margin = options.TryGetValue("margin", out var marginArg)
            ? int.Parse(marginArg)
            : CaveEntranceIsoRenderer.DefaultMargin;
        var names = LoadNames(staging);

        var xray = options.ContainsKey("xray");
        var renderer = new CaveEntranceIsoRenderer();
        var view = renderer.Render(staging, entrance, names, scale, margin, minZ, maxZ, xray);

        var path = options.TryGetValue("out", out var outArg)
            ? Path.GetFullPath(outArg)
            : Path.Combine(staging,
                $"entrance_{index}_{entrance.EntranceX}_{entrance.EntranceY}.png");
        PngWriter.WritePng(path, view.Width, view.Height, view.Pixels, CompressionLevel.Optimal);
        Console.WriteLine(
            $"entrance {index}/{entrances.Count} at ({entrance.EntranceX},{entrance.EntranceY}) " +
            $"depth {entrance.SurfaceZ - entrance.EndFloorZ}, {entrance.Cells.Count} cells, " +
            $"{(entrance.ReachesCavern ? "reaches a cavern" : "ends blind")}: {path} " +
            $"({view.Width}x{view.Height}, {scale} px/block)");
        Console.WriteLine(
            "legend: green = mouth cell, amber = tube interior, purple = tube end, " +
            "blue = cave void (caverns, level paths), dim colors = terrain surface");
        return 0;
    }

    /// <summary>
    ///     Loads the cave entrance tubes recorded in the staging manifest. Accepts either
    ///     the standalone writer's PascalCase or the server writer's camelCase keys.
    /// </summary>
    /// <param name="staging">Staging directory holding <c>plan.json</c>.</param>
    /// <returns>Entrance tubes in placement order.</returns>
    private static List<CaveEntranceTube> LoadCaveEntrances(string staging)
    {
        var path = Path.Combine(staging, "plan.json");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"plan.json not found in {staging}.", path);
        }

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        if (!TryGetProperty(root, "caveEntrances", out var list)
            || list.ValueKind != JsonValueKind.Array)
        {
            return new List<CaveEntranceTube>();
        }

        var entrances = new List<CaveEntranceTube>();
        foreach (var entry in list.EnumerateArray())
        {
            var cells = new List<CaveTubeCell>();
            if (TryGetProperty(entry, "cells", out var cellList)
                && cellList.ValueKind == JsonValueKind.Array)
            {
                foreach (var cell in cellList.EnumerateArray())
                {
                    cells.Add(new CaveTubeCell
                    {
                        X = IntOf(cell, "x"),
                        Y = IntOf(cell, "y"),
                        FloorZ = IntOf(cell, "floorZ"),
                        Height = IntOf(cell, "height")
                    });
                }
            }

            entrances.Add(new CaveEntranceTube
            {
                EntranceX = IntOf(entry, "entranceX"),
                EntranceY = IntOf(entry, "entranceY"),
                SurfaceZ = IntOf(entry, "surfaceZ"),
                HeadingX = IntOf(entry, "headingX"),
                HeadingY = IntOf(entry, "headingY"),
                ReachesCavern = BoolOf(entry, "reachesCavern"),
                Cells = cells
            });
        }

        return entrances;
    }

    /// <summary>
    ///     Case-insensitive property lookup on a JSON object.
    /// </summary>
    /// <param name="element">JSON object.</param>
    /// <param name="name">Property name to find, ignoring case.</param>
    /// <param name="value">Found value.</param>
    /// <returns>true if found.</returns>
    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            value = property.Value;
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    ///     Reads an integer property from a JSON object, or zero when absent.
    /// </summary>
    /// <param name="element">JSON object.</param>
    /// <param name="name">Property name.</param>
    /// <returns>Integer value.</returns>
    private static int IntOf(JsonElement element, string name)
    {
        return TryGetProperty(element, name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : 0;
    }

    /// <summary>
    ///     Reads a boolean property from a JSON object, or false when absent.
    /// </summary>
    /// <param name="element">JSON object.</param>
    /// <param name="name">Property name.</param>
    /// <returns>Boolean value.</returns>
    private static bool BoolOf(JsonElement element, string name)
    {
        return TryGetProperty(element, name, out var value)
               && value.ValueKind == JsonValueKind.True;
    }

    /// <summary>
    ///     Locates a repo-relative path by searching upward from the working directory and
    ///     from the assembly directory.
    /// </summary>
    /// <param name="relativePath">Path relative to the repository root.</param>
    /// <param name="optionName">Option name to name in the error message.</param>
    /// <returns>Absolute path.</returns>
    private static string LocateRepoPath(string relativePath, string optionName)
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(start);
            while (directory != null)
            {
                var candidate = Path.Combine(directory.FullName, relativePath);
                if (File.Exists(candidate) || Directory.Exists(candidate)) return candidate;
                directory = directory.Parent;
            }
        }

        throw new FileNotFoundException(
            $"could not find {relativePath} from the working directory or its parents; " +
            $"pass {optionName}.");
    }

    /// <summary>
    ///     Resolves the Z range: explicit --z MIN MAX, else the plan's bedrock to surface.
    /// </summary>
    private static (int MinZ, int MaxZ) ZRange(Dictionary<string, string> options, string staging)
    {
        if (options.TryGetValue("z", out var z))
        {
            var parts = z.Split(',',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length != 2) throw new ArgumentException("--z takes two numbers: MIN,MAX");
            return (int.Parse(parts[0]), int.Parse(parts[1]));
        }

        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(staging, "plan.json")));
        var root = document.RootElement;
        // The standalone manifest writes MinZ/MaxZ; the server manifest spells the
        // segment index bounds minSegmentZ/maxSegmentZ.
        if (TryGetProperty(root, "MinZ", out var minZ) && TryGetProperty(root, "MaxZ", out var maxZ))
        {
            return (minZ.GetInt32(), maxZ.GetInt32());
        }

        if (TryGetProperty(root, "MinSegmentZ", out var minSeg)
            && TryGetProperty(root, "MaxSegmentZ", out var maxSeg))
        {
            return (minSeg.GetInt32() * DecodedSegment.Length,
                (maxSeg.GetInt32() + 1) * DecodedSegment.Length - 1);
        }

        throw new InvalidDataException("plan.json carries no Z range; pass --z MIN,MAX.");
    }

    /// <summary>
    ///     Loads template entity ID to name mapping from the manifest. The server's
    ///     manifest spells the key <c>resolvedTemplates</c>; the standalone tool writes
    ///     <c>templates</c>.
    /// </summary>
    private static Dictionary<ulong, string> LoadNames(string staging)
    {
        var path = Path.Combine(staging, "plan.json");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"plan.json not found in {staging}; template names will be unresolved.", path);
        }

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        JsonElement property = default;
        var found = false;
        foreach (var candidate in new[] { "resolvedTemplates", "templates" })
        {
            foreach (var entry in root.EnumerateObject())
            {
                if (!entry.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase)) continue;
                property = entry.Value;
                found = true;
                break;
            }

            if (found) break;
        }

        if (!found)
        {
            throw new InvalidDataException(
                $"plan.json at {path} carries no template name mapping.");
        }

        var names = new Dictionary<ulong, string>();
        foreach (var entry in property.EnumerateObject())
        {
            names[entry.Value.GetUInt64()] = entry.Name;
        }

        return names;
    }

    /// <summary>
    ///     Prints the color legend for the templates present in the plan.
    /// </summary>
    private static void Legend(IReadOnlyDictionary<ulong, string> names)
    {
        Console.WriteLine("legend:");
        foreach (var name in names.Values.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n))
        {
            var (r, g, b) = SegmentSliceRenderer.ColorOf(
                names.First(kv => kv.Value.Equals(name, StringComparison.OrdinalIgnoreCase)).Key, names);
            Console.WriteLine($"  {r,3},{g,3},{b,3}  {name}");
        }
    }

    // ---------------------------------------------------------------- options

    /// <summary>
    ///     Parses <c>--key value</c> and <c>--flag</c> options into a dictionary.
    ///     Multi-value options are comma-separated (<c>--center 1000,1190</c>,
    ///     <c>--z -64,28</c>); a value beginning with <c>--</c> is an option, not data.
    /// </summary>
    private static Dictionary<string, string> ParseOptions(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; ++i)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"unexpected argument: {args[i]}");
            }

            var key = args[i][2..];
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                options[key] = args[++i];
            }
            else
            {
                options[key] = "true";
            }
        }

        return options;
    }

    /// <summary>
    ///     Gets a required option value or throws.
    /// </summary>
    private static string Required(Dictionary<string, string> options, string key)
    {
        return options.TryGetValue(key, out var value)
            ? value
            : throw new ArgumentException($"--{key} is required.");
    }
}

/// <summary>
///     Deterministic offline template resolution: every template name referenced by the
///     profile receives a sequential placeholder entity ID from a reserved base, so that
///     segment blobs are reproducible and inspectable without a live template set.
/// </summary>
internal static class PlaceholderTemplates
{
    /// <summary>
    ///     Base of the placeholder template entity ID range.
    /// </summary>
    private const ulong Base = 0x7FFE_0000_0000_0000UL;

    /// <summary>
    ///     Resolves every template name the profile references, in first-reference order.
    /// </summary>
    public static WorldGenResolvedTemplates ForProfile(WorldGenProfile profile)
    {
        var names = new List<string> { profile.BedrockTemplate, "Water" };
        names.AddRange(profile.StoneBands.Select(band => band.Template));
        if (profile.Biomes is { } biomes)
        {
            names.Add(biomes.OceanFloorTemplate);
            names.Add(biomes.WaterFloorTemplate);
            if (biomes.Swamp is { } swamp) names.Add(swamp.Template);
            foreach (var definition in biomes.Definitions.Values)
            {
                names.Add(definition.SurfaceTemplate);
                names.Add(definition.SubSurfaceTemplate);
                if (definition.Decorations is not null)
                {
                    names.AddRange(definition.Decorations.Select(d => d.Template));
                }
            }
        }

        var resolved = names.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select((name, index) => (name, Base + (ulong)index))
            .ToList();
        return new WorldGenResolvedTemplates(resolved);
    }
}
