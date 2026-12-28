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
using System.Text.RegularExpressions;

namespace Sovereign.WorldGen.Output;

/// <summary>
///     Appearance of one block template: the tile sprite IDs used for its front and top
///     faces, as stored on the template entity (<c>BlockTile</c>).
/// </summary>
/// <param name="FrontTileId">Tile sprite ID of the front face.</param>
/// <param name="TopTileId">Tile sprite ID of the top face.</param>
public readonly record struct BlockTemplateAppearance(int FrontTileId, int TopTileId);

/// <summary>
///     Block template appearances read from the server's baseline migration: the same
///     <c>INSERT INTO Entity</c> seed rows that give a fresh server database its template
///     entities. Names that are seeded without tile IDs (NPC and item templates such as
///     the decoration placeholders) are absent from the table; they are not blocks.
/// </summary>
public sealed partial class BlockTemplateTable
{
    private readonly Dictionary<string, BlockTemplateAppearance> byName;

    private BlockTemplateTable(Dictionary<string, BlockTemplateAppearance> byName)
    {
        this.byName = byName;
    }

    /// <summary>
    ///     Number of block templates in the table.
    /// </summary>
    public int Count => byName.Count;

    /// <summary>
    ///     Loads the table from the migration seed SQL.
    /// </summary>
    /// <param name="path">Path to <c>Full_sqlite.sql</c>.</param>
    /// <returns>Template table.</returns>
    /// <exception cref="FileNotFoundException">If the file does not exist.</exception>
    /// <exception cref="InvalidDataException">If no block templates are found.</exception>
    public static BlockTemplateTable LoadFromSeedSql(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Seed SQL not found: {path}", path);
        }

        return ParseSeedSql(File.ReadAllText(path));
    }

    /// <summary>
    ///     Parses the block template seed rows from SQL text.
    /// </summary>
    /// <param name="sql">Migration SQL text.</param>
    /// <returns>Template table.</returns>
    /// <exception cref="InvalidDataException">If no block templates are found.</exception>
    public static BlockTemplateTable ParseSeedSql(string sql)
    {
        var byName = new Dictionary<string, BlockTemplateAppearance>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in EntityInsertRegex().Matches(sql))
        {
            var columns = match.Groups[1].Value.Split(',').Select(column => column.Trim()).ToList();
            var nameIndex = columns.FindIndex(column => column.Equals("name", StringComparison.OrdinalIgnoreCase));
            var frontIndex = columns.FindIndex(column =>
                column.Equals("front_tile_id", StringComparison.OrdinalIgnoreCase));
            var topIndex = columns.FindIndex(column =>
                column.Equals("top_tile_id", StringComparison.OrdinalIgnoreCase));
            if (nameIndex < 0 || frontIndex < 0 || topIndex < 0) continue;

            var values = SplitValues(match.Groups[2].Value);
            if (values.Count != columns.Count)
            {
                throw new InvalidDataException(
                    $"Entity seed row has {columns.Count} columns but {values.Count} values: {match.Value}");
            }

            var name = Unquote(values[nameIndex]);
            var front = int.Parse(values[frontIndex]);
            var top = int.Parse(values[topIndex]);
            byName[name] = new BlockTemplateAppearance(front, top);
        }

        if (byName.Count == 0)
        {
            throw new InvalidDataException("No block template seed rows found in the SQL text.");
        }

        return new BlockTemplateTable(byName);
    }

    /// <summary>
    ///     Finds the appearance of a block template by name.
    /// </summary>
    /// <param name="templateName">Template name.</param>
    /// <returns>Appearance, or null if the name is not a block template.</returns>
    public BlockTemplateAppearance? Find(string templateName)
    {
        return byName.TryGetValue(templateName, out var appearance) ? appearance : null;
    }

    /// <summary>
    ///     Splits a SQL VALUES payload on commas that are not inside a quoted string.
    /// </summary>
    /// <param name="payload">Payload text between the outer parentheses.</param>
    /// <returns>Trimmed value tokens.</returns>
    private static List<string> SplitValues(string payload)
    {
        var values = new List<string>();
        var start = 0;
        var quoted = false;
        for (var i = 0; i < payload.Length; ++i)
        {
            if (payload[i] == '\'') quoted = !quoted;
            if (payload[i] != ',' || quoted) continue;
            values.Add(payload[(start..i)].Trim());
            start = i + 1;
        }

        values.Add(payload[start..].Trim());
        return values;
    }

    /// <summary>
    ///     Strips surrounding single quotes from a SQL string literal.
    /// </summary>
    /// <param name="token">Value token.</param>
    /// <returns>Unquoted value.</returns>
    private static string Unquote(string token)
    {
        return token.Length >= 2 && token[0] == '\'' && token[^1] == '\''
            ? token[1..^1]
            : token;
    }

    /// <summary>
    ///     Matches a seeded entity insert with its column and value lists.
    /// </summary>
    [GeneratedRegex(@"INSERT\s+INTO\s+Entity\s*\(([^)]*)\)\s*VALUES\s*\(([^;)]*)\)\s*;",
        RegexOptions.IgnoreCase)]
    private static partial Regex EntityInsertRegex();
}
