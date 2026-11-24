using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Lookup index <c>regulation-index.json</c> of a satellite: the regulations of the Regulation folder with their
/// namespace, lookup names and value keys, so a reader can map an entry key (<c>Lookup.Key[.Property]</c>) to a
/// lookup value without the regulation files. It holds no values.
/// </summary>
public sealed class LexRegulationIndex
{
    /// <summary>Format version, 1</summary>
    public int Schema { get; init; }

    /// <summary>Regulations of the satellite files, in file order</summary>
    public List<LexIndexRegulation> Regulations { get; init; } = [];

    /// <summary>
    /// Index of the Regulation folder of a satellite
    /// </summary>
    internal static LexRegulationIndex Build(string satelliteDirectory)
    {
        var data = RegulationReader.Read(satelliteDirectory);
        var regulations = new List<LexIndexRegulation>();
        foreach (var (name, ns) in data.Regulations)
        {
            var lookups = new List<LexIndexLookup>();
            foreach (var lookup in data.Lookups.Where(x => string.Equals(x.Regulation, name, StringComparison.Ordinal)))
            {
                // the same lookup in several files of one regulation is listed once
                var existing = lookups.FirstOrDefault(x => string.Equals(x.Name, lookup.Name, StringComparison.Ordinal));
                if (existing == null)
                {
                    existing = new LexIndexLookup { Name = lookup.Name };
                    lookups.Add(existing);
                }
                existing.Keys.AddRange(lookup.Values.Select(x => x.Key));
            }
            regulations.Add(new LexIndexRegulation { Name = name, Namespace = ns, Lookups = lookups });
        }
        return new LexRegulationIndex { Schema = PackageJson.SchemaVersion, Regulations = regulations };
    }

    /// <summary>
    /// Deterministic JSON bytes
    /// </summary>
    internal byte[] ToBytes() =>
        PackageJson.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schema", Schema);
            writer.WriteStartArray("regulations");
            foreach (var regulation in Regulations)
            {
                writer.WriteStartObject();
                writer.WriteString("name", regulation.Name);
                if (regulation.Namespace != null)
                {
                    writer.WriteString("namespace", regulation.Namespace);
                }
                writer.WriteStartArray("lookups");
                foreach (var lookup in regulation.Lookups)
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", lookup.Name);
                    writer.WriteStartArray("keys");
                    foreach (var key in lookup.Keys)
                    {
                        writer.WriteStringValue(key);
                    }
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        });

    /// <summary>
    /// Parse an index
    /// </summary>
    /// <exception cref="PackageFormatException">The index is invalid</exception>
    internal static LexRegulationIndex Parse(ReadOnlySpan<byte> json)
    {
        using var document = PackageJson.Parse(json, LexNames.IndexFileName);
        var root = document.RootElement;
        var schema = PackageJson.Schema(root, LexNames.IndexFileName);
        var problems = new List<string>();
        var regulations = new List<LexIndexRegulation>();
        foreach (var (item, path) in PackageJson.Array(root, "regulations", null, problems, required: true))
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                problems.Add($"{path}: object expected");
                continue;
            }
            var lookups = new List<LexIndexLookup>();
            foreach (var (lookup, lookupPath) in PackageJson.Array(item, "lookups", path, problems, required: true))
            {
                if (lookup.ValueKind != JsonValueKind.Object)
                {
                    problems.Add($"{lookupPath}: object expected");
                    continue;
                }
                var keys = new List<string>();
                foreach (var (key, keyPath) in PackageJson.Array(lookup, "keys", lookupPath, problems, required: true))
                {
                    if (key.ValueKind != JsonValueKind.String)
                    {
                        problems.Add($"{keyPath}: string expected");
                        continue;
                    }
                    keys.Add(key.GetString());
                }
                lookups.Add(new LexIndexLookup { Name = PackageJson.RequiredString(lookup, "name", lookupPath, problems), Keys = keys });
            }
            regulations.Add(new LexIndexRegulation
            {
                Name = PackageJson.RequiredString(item, "name", path, problems),
                Namespace = PackageJson.OptionalString(item, "namespace", path, problems),
                Lookups = lookups
            });
        }
        PackageJson.ThrowIfAny(problems, LexNames.IndexFileName);
        return new LexRegulationIndex { Schema = schema, Regulations = regulations };
    }
}
