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
using System.Linq;
using System.Text.Json;

namespace Sovereign.WorldGen.Output;

/// <summary>
///     Sentinel tile sprite IDs, matching the client's <c>TileSprite</c> constants.
/// </summary>
public static class TileSpriteIds
{
    /// <summary>
    ///     No neighbouring tile sprite (air).
    /// </summary>
    public const int Empty = -1;

    /// <summary>
    ///     Neighbouring tile sprite is obscured.
    /// </summary>
    public const int Obscured = -2;

    /// <summary>
    ///     Matches any neighbouring tile sprite.
    /// </summary>
    public const int Wildcard = -3;
}

/// <summary>
///     Directions around a tile face in its own plane. Values are single-bit flags;
///     note that the client's own <c>DirectionFlag</c> enum lacks explicit values and so
///     cannot represent a set of directions, but its tile patterns never use the
///     obscured-neighbour sentinel, so the difference is unobservable on current data.
/// </summary>
[Flags]
public enum TileDirection
{
    /// <summary>No direction.</summary>
    None = 0,

    /// <summary>Positive second axis of the face plane (+Y for a top face, +Z for a front face).</summary>
    North = 1,

    /// <summary>North plus east.</summary>
    Northeast = 2,

    /// <summary>Positive X.</summary>
    East = 4,

    /// <summary>South plus east.</summary>
    Southeast = 8,

    /// <summary>Negative second axis of the face plane.</summary>
    South = 16,

    /// <summary>South plus west.</summary>
    Southwest = 32,

    /// <summary>Negative X.</summary>
    West = 64,

    /// <summary>North plus west.</summary>
    Northwest = 128
}

/// <summary>
///     The eight neighbouring tile sprite IDs observed around a block face, plus which
///     of those neighbours are obscured, exactly as the client's tile context matcher
///     consumes them.
/// </summary>
public readonly record struct TileNeighbourKey(
    int North, int Northeast, int East, int Southeast, int South, int Southwest, int West, int Northwest,
    TileDirection ObscuredNeighbours);

/// <summary>
///     One sprite to draw for a face: a source rectangle on a decoded spritesheet.
/// </summary>
public sealed class ResolvedSpriteSlice
{
    /// <summary>
    ///     Spritesheet image holding the sprite.
    /// </summary>
    public required RgbaImage Sheet { get; init; }

    /// <summary>
    ///     Left edge of the sprite on the spritesheet, in pixels.
    /// </summary>
    public required int X { get; init; }

    /// <summary>
    ///     Top edge of the sprite on the spritesheet, in pixels.
    /// </summary>
    public required int Y { get; init; }

    /// <summary>
    ///     Width of the sprite in pixels.
    /// </summary>
    public required int Width { get; init; }

    /// <summary>
    ///     Height of the sprite in pixels.
    /// </summary>
    public required int Height { get; init; }
}

/// <summary>
///     The sprites a block face draws, in draw order, and whether the face is opaque.
/// </summary>
public sealed class ResolvedFace
{
    /// <summary>
    ///     True when every sprite of the face is fully opaque (the client's
    ///     <c>Sprite.Opaque</c> test), so nothing behind the face can show through.
    /// </summary>
    public required bool Opaque { get; init; }

    /// <summary>
    ///     Slices to blend in order over the background of the face.
    /// </summary>
    public required IReadOnlyList<ResolvedSpriteSlice> Slices { get; init; }
}

/// <summary>
///     Loads the client's sprite definitions (tile sprites, animated sprites, sprites,
///     spritesheets) from a client Data directory and resolves block faces through the
///     same tile-context matching the client's <c>BlockAnimatedSpriteCache</c> and
///     <c>TileSprite</c> use. Read-only mirror of that pipeline: the definitions are the
///     source of truth, this class only reproduces the lookup order and rules.
/// </summary>
public sealed class ClientSpriteCatalog
{
    /// <summary>
    ///     File name of the tile sprite definitions.
    /// </summary>
    private const string TileSpriteDefinitionsFile = "TileSpriteDefinitions.json";

    /// <summary>
    ///     File name of the animated sprite definitions.
    /// </summary>
    private const string AnimatedSpriteDefinitionsFile = "AnimatedSpriteDefinitions.json";

    /// <summary>
    ///     File name of the sprite definitions.
    /// </summary>
    private const string SpriteDefinitionsFile = "SpriteDefinitions.json";

    /// <summary>
    ///     Default animation phase; block faces are always resolved from this phase.
    /// </summary>
    private const string DefaultPhase = "Default";

    /// <summary>
    ///     Face orientation used for block faces.
    /// </summary>
    private const string BlockFace = "South";

    private readonly Dictionary<int, AnimatedSpriteDefinition> animatedSprites;
    private readonly Dictionary<int, bool> opaqueBySprite = new();
    private readonly Dictionary<ResolvedKey, ResolvedFace> resolvedFaces = new();
    private readonly Dictionary<string, RgbaImage> sheetImages = new();
    private readonly Dictionary<string, SpriteSheetDefinition> sheets;
    private readonly Dictionary<int, SpriteEntry> sprites;
    private readonly Dictionary<int, TileSpriteDefinition> tileSprites;

    private ClientSpriteCatalog(Dictionary<int, TileSpriteDefinition> tileSprites,
        Dictionary<int, AnimatedSpriteDefinition> animatedSprites,
        Dictionary<int, SpriteEntry> sprites,
        Dictionary<string, SpriteSheetDefinition> sheets, string spritesheetDirectory)
    {
        this.tileSprites = tileSprites;
        this.animatedSprites = animatedSprites;
        this.sprites = sprites;
        this.sheets = sheets;
        this.spritesheetDirectory = spritesheetDirectory;
    }

    /// <summary>
    ///     Directory holding the spritesheet PNGs.
    /// </summary>
    private string spritesheetDirectory { get; }

    /// <summary>
    ///     Number of tile sprites loaded.
    /// </summary>
    public int TileSpriteCount => tileSprites.Count;

    /// <summary>
    ///     Loads the client's sprite data from a client Data directory.
    /// </summary>
    /// <param name="clientDataDirectory">Client <c>Data</c> directory (holding
    ///     <c>Sprite/</c> and <c>Spritesheet/</c>).</param>
    /// <returns>Loaded catalog.</returns>
    /// <exception cref="DirectoryNotFoundException">If the directory or its definition
    ///     files are missing.</exception>
    public static ClientSpriteCatalog Load(string clientDataDirectory)
    {
        var spriteDirectory = Path.Combine(clientDataDirectory, "Sprite");
        var spritesheetDirectory = Path.Combine(clientDataDirectory, "Spritesheet");
        if (!Directory.Exists(spriteDirectory) || !Directory.Exists(spritesheetDirectory))
        {
            throw new DirectoryNotFoundException(
                $"Client data directory is missing Sprite/ or Spritesheet/: {clientDataDirectory}");
        }

        var tileSprites = LoadTileSprites(Path.Combine(spriteDirectory, TileSpriteDefinitionsFile));
        var animatedSprites =
            LoadAnimatedSprites(Path.Combine(spriteDirectory, AnimatedSpriteDefinitionsFile));
        var sprites = LoadSprites(Path.Combine(spriteDirectory, SpriteDefinitionsFile));
        var sheets = LoadSheets(spritesheetDirectory);
        return new ClientSpriteCatalog(tileSprites, animatedSprites, sprites, sheets,
            spritesheetDirectory);
    }

    /// <summary>
    ///     Resolves a block face to its sprites through the tile context matcher.
    /// </summary>
    /// <param name="tileSpriteId">Tile sprite ID for the face (the template's top or front
    ///     tile ID).</param>
    /// <param name="neighbours">Neighbouring tile sprite IDs in the face plane.</param>
    /// <param name="obscured">Whether the face itself is obscured (a block sits directly
    ///     above a top face); selects the obscured animated sprites.</param>
    /// <param name="timeUs">Animation time in microseconds.</param>
    /// <returns>Resolved sprites and opacity.</returns>
    /// <exception cref="InvalidOperationException">If the tile sprite has no matching
    ///     context, which the client treats as a fatal data error.</exception>
    public ResolvedFace Resolve(int tileSpriteId, in TileNeighbourKey neighbours, bool obscured,
        ulong timeUs)
    {
        var key = new ResolvedKey(tileSpriteId, neighbours, obscured, timeUs);
        if (resolvedFaces.TryGetValue(key, out var cached)) return cached;

        if (!tileSprites.TryGetValue(tileSpriteId, out var tileSprite))
        {
            throw new InvalidDataException(
                $"Tile sprite {tileSpriteId} is not defined in {TileSpriteDefinitionsFile}.");
        }

        var context = FindMatchingContext(tileSprite, neighbours)
                      ?? throw new InvalidOperationException(
                          $"No tile context of tile sprite {tileSpriteId} matches the neighbour set.");

        var animatedSpriteIds = obscured
            ? context.ObscuredAnimatedSpriteIds
            : context.AnimatedSpriteIds;

        var slices = new List<ResolvedSpriteSlice>(animatedSpriteIds.Count);
        var opaque = false;
        foreach (var animatedSpriteId in animatedSpriteIds)
        {
            if (!animatedSprites.TryGetValue(animatedSpriteId, out var animated))
            {
                throw new InvalidDataException(
                    $"Animated sprite {animatedSpriteId} is not defined in " +
                    $"{AnimatedSpriteDefinitionsFile} (referenced by tile sprite {tileSpriteId}).");
            }

            var frame = (int)((timeUs / animated.Timestep) % (ulong)animated.SpriteIds.Count);
            var spriteId = animated.SpriteIds[frame];
            slices.Add(SliceOf(spriteId));
            opaque = opaque || IsSpriteOpaque(spriteId);
        }

        var resolved = new ResolvedFace { Opaque = opaque, Slices = slices };
        resolvedFaces[key] = resolved;
        return resolved;
    }

    /// <summary>
    ///     Builds the spritesheet slice for a sprite ID.
    /// </summary>
    /// <param name="spriteId">Sprite ID.</param>
    /// <returns>Slice.</returns>
    private ResolvedSpriteSlice SliceOf(int spriteId)
    {
        if (!sprites.TryGetValue(spriteId, out var sprite))
        {
            throw new InvalidDataException(
                $"Sprite {spriteId} is not defined in {SpriteDefinitionsFile}.");
        }

        if (!sheets.TryGetValue(sprite.SpritesheetName, out var sheet))
        {
            throw new InvalidDataException(
                $"Spritesheet '{sprite.SpritesheetName}' (referenced by sprite {spriteId}) has no " +
                "definition file in Spritesheet/.");
        }

        return new ResolvedSpriteSlice
        {
            Sheet = SheetImage(sprite.SpritesheetName),
            X = sprite.Column * sheet.SpriteWidth,
            Y = sprite.Row * sheet.SpriteHeight,
            Width = sheet.SpriteWidth,
            Height = sheet.SpriteHeight
        };
    }

    /// <summary>
    ///     Gets a decoded spritesheet image, loading it on first use.
    /// </summary>
    /// <param name="filename">Spritesheet filename.</param>
    /// <returns>Decoded image.</returns>
    private RgbaImage SheetImage(string filename)
    {
        if (sheetImages.TryGetValue(filename, out var image)) return image;
        var path = Path.Combine(spritesheetDirectory, filename);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Spritesheet image not found: {path}", path);
        }

        image = PngReader.Read(path);
        sheetImages[filename] = image;
        return image;
    }

    /// <summary>
    ///     Tests whether a sprite has no transparent pixels (the client's
    ///     <c>SpriteSheet.CheckOpacity</c>).
    /// </summary>
    /// <param name="spriteId">Sprite ID.</param>
    /// <returns>True if every pixel of the sprite is opaque.</returns>
    private bool IsSpriteOpaque(int spriteId)
    {
        if (opaqueBySprite.TryGetValue(spriteId, out var opaque)) return opaque;
        var slice = SliceOf(spriteId);
        opaque = true;
        for (var y = 0; y < slice.Height && opaque; ++y)
        {
            for (var x = 0; x < slice.Width; ++x)
            {
                var alpha = slice.Sheet.Pixels[((slice.Y + y) * slice.Sheet.Width + slice.X + x) * 4 + 3];
                if (alpha == 255) continue;
                opaque = false;
                break;
            }
        }

        opaqueBySprite[spriteId] = opaque;
        return opaque;
    }

    /// <summary>
    ///     Finds the first tile context in matching order that accepts the observed
    ///     neighbours.
    /// </summary>
    /// <param name="tileSprite">Tile sprite whose contexts are searched.</param>
    /// <param name="neighbours">Observed neighbours.</param>
    /// <returns>Matching context, or null.</returns>
    private static TileContextDefinition? FindMatchingContext(TileSpriteDefinition tileSprite,
        TileNeighbourKey neighbours)
    {
        foreach (var context in tileSprite.Contexts)
        {
            if (IsMatch(context, neighbours)) return context;
        }

        return null;
    }

    /// <summary>
    ///     Determines whether a tile context matches the observed neighbours, using the
    ///     client's per-direction rule.
    /// </summary>
    /// <param name="context">Tile context.</param>
    /// <param name="neighbours">Observed neighbours.</param>
    /// <returns>True on a match.</returns>
    private static bool IsMatch(TileContextDefinition context, in TileNeighbourKey neighbours)
    {
        return DirectionMatches(context.NorthTileSpriteId, neighbours.North,
                   neighbours.ObscuredNeighbours.HasFlag(TileDirection.North)) &&
               DirectionMatches(context.NortheastTileSpriteId, neighbours.Northeast,
                   neighbours.ObscuredNeighbours.HasFlag(TileDirection.Northeast)) &&
               DirectionMatches(context.EastTileSpriteId, neighbours.East,
                   neighbours.ObscuredNeighbours.HasFlag(TileDirection.East)) &&
               DirectionMatches(context.SoutheastTileSpriteId, neighbours.Southeast,
                   neighbours.ObscuredNeighbours.HasFlag(TileDirection.Southeast)) &&
               DirectionMatches(context.SouthTileSpriteId, neighbours.South,
                   neighbours.ObscuredNeighbours.HasFlag(TileDirection.South)) &&
               DirectionMatches(context.SouthwestTileSpriteId, neighbours.Southwest,
                   neighbours.ObscuredNeighbours.HasFlag(TileDirection.Southwest)) &&
               DirectionMatches(context.WestTileSpriteId, neighbours.West,
                   neighbours.ObscuredNeighbours.HasFlag(TileDirection.West)) &&
               DirectionMatches(context.NorthwestTileSpriteId, neighbours.Northwest,
                   neighbours.ObscuredNeighbours.HasFlag(TileDirection.Northwest));
    }

    /// <summary>
    ///     Matches one direction of a tile context pattern (the client's
    ///     <c>DirectionMatches</c>).
    /// </summary>
    /// <param name="patternId">Pattern value from the context.</param>
    /// <param name="tileId">Observed neighbouring tile sprite ID.</param>
    /// <param name="obscured">Whether the neighbour is obscured.</param>
    /// <returns>True if the direction matches.</returns>
    private static bool DirectionMatches(int patternId, int tileId, bool obscured)
    {
        return patternId == TileSpriteIds.Wildcard ||
               (patternId == TileSpriteIds.Obscured && obscured) ||
               patternId == tileId;
    }

    /// <summary>
    ///     Loads and orders the tile sprite definitions. Context order is the client's
    ///     priority order: fewest wildcards first, then descending north/east/south/west
    ///     pattern values.
    /// </summary>
    /// <param name="path">Path to the definitions file.</param>
    /// <returns>Tile sprites by ID.</returns>
    private static Dictionary<int, TileSpriteDefinition> LoadTileSprites(string path)
    {
        var dto = ReadJson<TileSpriteDefinitionsDto>(path);
        var result = new Dictionary<int, TileSpriteDefinition>();
        foreach (var tileSprite in dto.TileSprites)
        {
            var contexts = tileSprite.TileContexts
                .Select(context => new TileContextDefinition
                {
                    NorthTileSpriteId = context.NorthTileSpriteId,
                    NortheastTileSpriteId = context.NortheastTileSpriteId,
                    EastTileSpriteId = context.EastTileSpriteId,
                    SoutheastTileSpriteId = context.SoutheastTileSpriteId,
                    SouthTileSpriteId = context.SouthTileSpriteId,
                    SouthwestTileSpriteId = context.SouthwestTileSpriteId,
                    WestTileSpriteId = context.WestTileSpriteId,
                    NorthwestTileSpriteId = context.NorthwestTileSpriteId,
                    AnimatedSpriteIds = context.AnimatedSpriteIds,
                    ObscuredAnimatedSpriteIds = context.ObscuredAnimatedSpriteIds
                })
                .OrderBy(GetWildcardCount)
                .ThenByDescending(context => context.NorthTileSpriteId)
                .ThenByDescending(context => context.EastTileSpriteId)
                .ThenByDescending(context => context.SouthTileSpriteId)
                .ThenByDescending(context => context.WestTileSpriteId)
                .ToList();
            result[tileSprite.Id] = new TileSpriteDefinition { Contexts = contexts };
        }

        return result;
    }

    /// <summary>
    ///     Counts wildcard directions in a tile context.
    /// </summary>
    /// <param name="context">Tile context.</param>
    /// <returns>Number of wildcard directions.</returns>
    private static int GetWildcardCount(TileContextDefinition context)
    {
        return (context.NorthTileSpriteId == TileSpriteIds.Wildcard ? 1 : 0)
               + (context.EastTileSpriteId == TileSpriteIds.Wildcard ? 1 : 0)
               + (context.SouthTileSpriteId == TileSpriteIds.Wildcard ? 1 : 0)
               + (context.WestTileSpriteId == TileSpriteIds.Wildcard ? 1 : 0)
               + (context.NortheastTileSpriteId == TileSpriteIds.Wildcard ? 1 : 0)
               + (context.SoutheastTileSpriteId == TileSpriteIds.Wildcard ? 1 : 0)
               + (context.SouthwestTileSpriteId == TileSpriteIds.Wildcard ? 1 : 0)
               + (context.NorthwestTileSpriteId == TileSpriteIds.Wildcard ? 1 : 0);
    }

    /// <summary>
    ///     Loads the animated sprite definitions, keeping only the default phase and the
    ///     block face orientation.
    /// </summary>
    /// <param name="path">Path to the definitions file.</param>
    /// <returns>Animated sprites by ID.</returns>
    private static Dictionary<int, AnimatedSpriteDefinition> LoadAnimatedSprites(string path)
    {
        var dto = ReadJson<AnimatedSpriteDefinitionsDto>(path);
        var result = new Dictionary<int, AnimatedSpriteDefinition>();
        foreach (var animatedSprite in dto.AnimatedSprites)
        {
            if (!animatedSprite.Phases.TryGetValue(DefaultPhase, out var phase))
            {
                throw new InvalidDataException(
                    $"Animated sprite {animatedSprite.Id} has no {DefaultPhase} phase.");
            }

            if (!phase.Faces.TryGetValue(BlockFace, out var face))
            {
                throw new InvalidDataException(
                    $"Animated sprite {animatedSprite.Id} has no {BlockFace} face.");
            }

            if (phase.AnimationTimestep == 0 || face.SpriteIds.Count == 0)
            {
                throw new InvalidDataException(
                    $"Animated sprite {animatedSprite.Id} has a zero frame time or no frames.");
            }

            result[animatedSprite.Id] = new AnimatedSpriteDefinition
            {
                Timestep = phase.AnimationTimestep,
                SpriteIds = face.SpriteIds
            };
        }

        return result;
    }

    /// <summary>
    ///     Loads the sprite definitions.
    /// </summary>
    /// <param name="path">Path to the definitions file.</param>
    /// <returns>Sprites by ID.</returns>
    private static Dictionary<int, SpriteEntry> LoadSprites(string path)
    {
        var dto = ReadJson<SpriteDefinitionsDto>(path);
        var result = new Dictionary<int, SpriteEntry>();
        foreach (var sprite in dto.Sprites)
        {
            result[sprite.Id] = new SpriteEntry
            {
                SpritesheetName = sprite.SpritesheetName,
                Row = sprite.Row,
                Column = sprite.Column
            };
        }

        return result;
    }

    /// <summary>
    ///     Loads every spritesheet definition file in the Spritesheet directory.
    /// </summary>
    /// <param name="spritesheetDirectory">Spritesheet directory.</param>
    /// <returns>Spritesheet definitions by filename.</returns>
    private static Dictionary<string, SpriteSheetDefinition> LoadSheets(string spritesheetDirectory)
    {
        var result = new Dictionary<string, SpriteSheetDefinition>();
        foreach (var file in Directory.EnumerateFiles(spritesheetDirectory, "*.json").Order())
        {
            var dto = ReadJson<SpriteSheetDefinitionDto>(file);
            if (dto.SpriteWidth <= 0 || dto.SpriteHeight <= 0)
            {
                throw new InvalidDataException($"Spritesheet definition {file} has a non-positive size.");
            }

            result[dto.Filename] = new SpriteSheetDefinition
            {
                SpriteWidth = dto.SpriteWidth,
                SpriteHeight = dto.SpriteHeight
            };
        }

        return result;
    }

    /// <summary>
    ///     Reads and deserializes a JSON file, reporting the path on failure.
    /// </summary>
    /// <typeparam name="T">DTO type.</typeparam>
    /// <param name="path">Path to the JSON file.</param>
    /// <returns>Deserialized value.</returns>
    private static T ReadJson<T>(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Client data file not found: {path}", path);
        }

        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path))
                   ?? throw new InvalidDataException($"Client data file {path} deserialized to null.");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"Failed to parse client data file {path}.", e);
        }
    }

    /// <summary>
    ///     Cache key for resolved faces.
    /// </summary>
    private readonly record struct ResolvedKey(int TileSpriteId, TileNeighbourKey Neighbours,
        bool Obscured, ulong TimeUs);

    /// <summary>
    ///     One loaded tile sprite with context list in matching order.
    /// </summary>
    private sealed class TileSpriteDefinition
    {
        public required List<TileContextDefinition> Contexts { get; init; }
    }

    /// <summary>
    ///     One tile context pattern.
    /// </summary>
    private sealed class TileContextDefinition
    {
        public required int NorthTileSpriteId { get; init; }
        public required int NortheastTileSpriteId { get; init; }
        public required int EastTileSpriteId { get; init; }
        public required int SoutheastTileSpriteId { get; init; }
        public required int SouthTileSpriteId { get; init; }
        public required int SouthwestTileSpriteId { get; init; }
        public required int WestTileSpriteId { get; init; }
        public required int NorthwestTileSpriteId { get; init; }
        public required List<int> AnimatedSpriteIds { get; init; }
        public required List<int> ObscuredAnimatedSpriteIds { get; init; }
    }

    /// <summary>
    ///     One loaded animated sprite, reduced to its block face.
    /// </summary>
    private sealed class AnimatedSpriteDefinition
    {
        public required ulong Timestep { get; init; }
        public required List<int> SpriteIds { get; init; }
    }

    /// <summary>
    ///     One loaded sprite.
    /// </summary>
    private sealed class SpriteEntry
    {
        public required string SpritesheetName { get; init; }
        public required int Row { get; init; }
        public required int Column { get; init; }
    }

    /// <summary>
    ///     One loaded spritesheet definition.
    /// </summary>
    private sealed class SpriteSheetDefinition
    {
        public required int SpriteWidth { get; init; }
        public required int SpriteHeight { get; init; }
    }

    // JSON DTOs mirroring the client's definition files.

    private sealed class TileSpriteDefinitionsDto
    {
        public List<TileSpriteDto> TileSprites { get; set; } = new();
    }

    private sealed class TileSpriteDto
    {
        public int Id { get; set; }
        public List<TileContextDto> TileContexts { get; set; } = new();
    }

    private sealed class TileContextDto
    {
        public int NorthTileSpriteId { get; set; } = TileSpriteIds.Wildcard;
        public int NortheastTileSpriteId { get; set; } = TileSpriteIds.Wildcard;
        public int EastTileSpriteId { get; set; } = TileSpriteIds.Wildcard;
        public int SoutheastTileSpriteId { get; set; } = TileSpriteIds.Wildcard;
        public int SouthTileSpriteId { get; set; } = TileSpriteIds.Wildcard;
        public int SouthwestTileSpriteId { get; set; } = TileSpriteIds.Wildcard;
        public int WestTileSpriteId { get; set; } = TileSpriteIds.Wildcard;
        public int NorthwestTileSpriteId { get; set; } = TileSpriteIds.Wildcard;
        public List<int> AnimatedSpriteIds { get; set; } = new();
        public List<int> ObscuredAnimatedSpriteIds { get; set; } = new();
    }

    private sealed class AnimatedSpriteDefinitionsDto
    {
        public List<AnimatedSpriteDto> AnimatedSprites { get; set; } = new();
    }

    private sealed class AnimatedSpriteDto
    {
        public int Id { get; set; }
        public Dictionary<string, AnimatedSpritePhaseDto> Phases { get; set; } = new();
    }

    private sealed class AnimatedSpritePhaseDto
    {
        public ulong AnimationTimestep { get; set; }
        public Dictionary<string, AnimatedSpriteFaceDto> Faces { get; set; } = new();
    }

    private sealed class AnimatedSpriteFaceDto
    {
        public List<int> SpriteIds { get; set; } = new();
    }

    private sealed class SpriteDefinitionsDto
    {
        public List<SpriteDto> Sprites { get; set; } = new();
    }

    private sealed class SpriteDto
    {
        public int Id { get; set; }
        public string SpritesheetName { get; set; } = string.Empty;
        public int Row { get; set; }
        public int Column { get; set; }
    }

    private sealed class SpriteSheetDefinitionDto
    {
        public string Filename { get; set; } = string.Empty;
        public int SpriteWidth { get; set; }
        public int SpriteHeight { get; set; }
    }
}
