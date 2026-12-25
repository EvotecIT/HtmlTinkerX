using HtmlTinkerX;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation;

namespace PSParseHTML.PowerShell;

/// <summary>
/// Converts PowerShell-friendly selector maps into the shared HtmlTinkerX DOM extraction model.
/// </summary>
internal static class HtmlDomPropertyMapConverter {
    private static readonly string[] DefinitionKeys = {
        "Selector", "Self", "Attribute", "ValueKind", "Value", "DataType", "Culture", "Pattern", "All", "Required", "DefaultValue", "Default",
        "ResolveUrl", "TreatEmptyAsMissing", "MinimumValueCount", "MaximumValueCount"
    };

    internal static IReadOnlyDictionary<string, HtmlDomFieldDefinition> Convert(IDictionary properties) {
        if (properties == null || properties.Count == 0) {
            throw new PSArgumentException("Property must contain at least one selector definition.");
        }

        Dictionary<string, HtmlDomFieldDefinition> definitions = new(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in properties) {
            string name = entry.Key?.ToString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name)) {
                throw new PSArgumentException("Property names cannot be empty.");
            }

            object? value = entry.Value == null ? null : HtmlPipelineInput.Unwrap(entry.Value);
            definitions[name] = value switch {
                string selector => new HtmlDomFieldDefinition { Selector = selector },
                HtmlDomFieldDefinition definition => definition,
                IDictionary map => ConvertDefinition(name, map),
                _ => throw new PSArgumentException(
                    $"Property '{name}' must be a CSS selector string, hashtable, or HtmlDomFieldDefinition.")
            };
        }

        return definitions;
    }

    internal static IReadOnlyList<IReadOnlyDictionary<string, object?>> ConvertExamples(IDictionary[] examples) {
        List<IReadOnlyDictionary<string, object?>> records = new(examples.Length);
        foreach (IDictionary example in examples) {
            Dictionary<string, object?> record = new(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry entry in example) {
                object? value = entry.Value == null ? null : HtmlPipelineInput.Unwrap(entry.Value);
                if (value is IEnumerable list and not string) {
                    List<object?> values = new();
                    foreach (object? item in list) values.Add(item == null ? null : HtmlPipelineInput.Unwrap(item));
                    value = values.ToArray();
                }

                record[entry.Key.ToString() ?? string.Empty] = value;
            }

            records.Add(record);
        }

        return records;
    }

    private static HtmlDomFieldDefinition ConvertDefinition(string propertyName, IDictionary map) {
        // An ignored key would return plausible but wrong data, such as text for Type = [decimal].
        foreach (object key in map.Keys) {
            string name = key.ToString() ?? string.Empty;
            if (DefinitionKeys.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            string hint = name.Equals("Type", StringComparison.OrdinalIgnoreCase) ? " Use DataType to convert the value." : string.Empty;
            throw new PSArgumentException(
                $"Property '{propertyName}' has an unknown setting '{name}'.{hint} Supported settings: {string.Join(", ", DefinitionKeys)}.");
        }

        HtmlDomFieldDefinition definition = new() {
            Selector = GetString(map, "Selector") ?? string.Empty,
            Attribute = GetString(map, "Attribute"),
            ValueKind = GetString(map, "ValueKind") ?? GetString(map, "Value") ?? "Text",
            DataType = GetDataType(map, propertyName),
            Culture = GetString(map, "Culture"),
            Pattern = GetString(map, "Pattern"),
            TreatEmptyAsMissing = GetBoolean(map, "TreatEmptyAsMissing"),
            MinimumValueCount = GetCount(map, "MinimumValueCount", propertyName),
            MaximumValueCount = GetCount(map, "MaximumValueCount", propertyName),
            All = GetBoolean(map, "All"),
            Required = GetBoolean(map, "Required"),
            ResolveUrl = GetBoolean(map, "ResolveUrl")
        };

        if (TryGetValue(map, "DefaultValue", out object? defaultValue)
            || TryGetValue(map, "Default", out defaultValue)) {
            definition.DefaultValue = definition.DataType == null || defaultValue == null
                ? defaultValue
                : HtmlPipelineInput.Unwrap(defaultValue);
        }

        if (string.IsNullOrWhiteSpace(definition.Selector)
            && !GetBoolean(map, "Self")) {
            throw new PSArgumentException(
                $"Property '{propertyName}' must define Selector or set Self to true.");
        }

        return definition;
    }

    private static int? GetCount(IDictionary map, string name, string propertyName) {
        if (!TryGetValue(map, name, out object? value) || value == null) {
            return null;
        }
        if (HtmlPipelineInput.Unwrap(value) is int count && count >= 0) {
            return count;
        }
        throw new PSArgumentException($"{name} for property '{propertyName}' must be a non-negative integer.");
    }

    private static Type? GetDataType(IDictionary map, string propertyName) {
        if (!TryGetValue(map, "DataType", out object? value) || value == null) {
            return null;
        }

        if (HtmlPipelineInput.Unwrap(value) is Type type) {
            return type;
        }

        throw new PSArgumentException($"DataType for property '{propertyName}' must be a .NET type, such as [decimal].");
    }

    private static string? GetString(IDictionary map, string name) =>
        TryGetValue(map, name, out object? value) && value != null
            ? value.ToString()
            : null;

    private static bool GetBoolean(IDictionary map, string name) {
        if (!TryGetValue(map, name, out object? value) || value == null) {
            return false;
        }

        if (value is bool boolean) {
            return boolean;
        }

        return LanguagePrimitives.IsTrue(value);
    }

    private static bool TryGetValue(IDictionary map, string name, out object? value) {
        foreach (DictionaryEntry entry in map) {
            if (entry.Key != null
                && string.Equals(entry.Key.ToString(), name, StringComparison.OrdinalIgnoreCase)) {
                value = entry.Value;
                return true;
            }
        }

        value = null;
        return false;
    }
}