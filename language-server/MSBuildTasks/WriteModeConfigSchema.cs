using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace UnturnedDat.MSBuildTasks;

/// <summary>
/// Writes all values from the mode config asset spec schema to a JSON schema file.
/// </summary>
public class WriteModeConfigSchema : Task
{
    [Required]
    public string InputFile { get; set; }

    [Required]
    public string OutputFile { get; set; }

    [Required]
    public string Name { get; set; }

    [Required]
    public string Description { get; set; }

    [Required]
    public string Id { get; set; }

    private static readonly HashSet<string> UnoverridableConfigs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Gameplay.Disable_Motion_Sickness_Options",
        "Version"
    };

    public override bool Execute()
    {
        JsonDocument jsonDoc;
        using (FileStream fs = new FileStream(InputFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            jsonDoc = JsonDocument.Parse(fs, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
                MaxDepth = 12
            });
        }

        try
        {
            using FileStream outFs = new FileStream(OutputFile, FileMode.Create, FileAccess.Write, FileShare.Read);
            using Utf8JsonWriter writer = new Utf8JsonWriter(outFs, new JsonWriterOptions
            {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                Indented = true
            });

            writer.WriteStartObject();

            writer.WriteString("$comment"u8, "This file is auto-generated on build. Don't manually edit this file."u8);
            writer.WriteString("$schema"u8, "https://json-schema.org/draft-07/schema"u8);
            writer.WriteString("$id"u8, Id);
            writer.WriteString("title"u8, Name);
            writer.WriteString("description"u8, Description);
            writer.WriteString("type"u8, "object"u8);

            List<TypeInfo> types = [];
            List<PropertyInfo> rootProperties = [];

            try
            {
                JsonElement typeArray = jsonDoc.RootElement.GetProperty("Types"u8);
                foreach (JsonElement type in typeArray.EnumerateArray())
                {
                    string typeName = type.GetProperty("Type"u8).GetString();
                    types.Add(new TypeInfo { Type = typeName, Json = type });
                }

                foreach (TypeInfo t in types)
                {
                    if (t.Json.TryGetProperty("Properties"u8, out JsonElement propertiesArray) && propertiesArray.ValueKind == JsonValueKind.Array)
                    {
                        t.Properties ??= new List<PropertyInfo>(propertiesArray.GetArrayLength());

                        // only include types from ModeConfigData, not ConfigData
                        if (!t.Json.TryGetProperty("IsModeSpecific"u8, out JsonElement imsElement) || imsElement.ValueKind != JsonValueKind.True)
                            continue;

                        foreach (JsonElement property in propertiesArray.EnumerateArray())
                        {
                            JsonElement typeElement = property.GetProperty("Type"u8);
                            if (typeElement.ValueKind == JsonValueKind.Object)
                                continue;

                            string propertyType = typeElement.GetString();
                            string key = property.GetProperty("Key"u8).GetString();

                            PropertyInfo p = new PropertyInfo
                            {
                                Key = key,
                                Type = propertyType,
                                TypeInfo = types.Find(t => t.Type.Equals(propertyType, StringComparison.OrdinalIgnoreCase)),
                                Json = property
                            };

                            t.Properties.Add(p);
                        }
                    }
                    else if (t.Json.TryGetProperty("Values"u8, out JsonElement enumArray) && enumArray.ValueKind == JsonValueKind.Array)
                    {
                        t.Enum ??= new List<(string, string)>(enumArray.GetArrayLength());
                        foreach (JsonElement value in enumArray.EnumerateArray())
                        {
                            if (value.ValueKind == JsonValueKind.String)
                            {
                                t.Enum.Add((value.GetString()!, null));
                            }
                            else if (value.ValueKind != JsonValueKind.Object)
                                continue;

                            t.Enum.Add((value.GetProperty("Value"u8).GetString()!, value.TryGetProperty("Description"u8, out JsonElement descElem) ? descElem.GetString()! : null));
                        }
                    }
                }

                JsonElement propertyArray = jsonDoc.RootElement.GetProperty("Properties"u8);
                foreach (JsonElement property in propertyArray.EnumerateArray())
                {
                    JsonElement typeElement = property.GetProperty("Type"u8);
                    if (typeElement.ValueKind == JsonValueKind.Object)
                        continue;

                    string propertyType = typeElement.GetString();
                    string key = property.GetProperty("Key"u8).GetString();

                    TypeInfo type = types.Find(t => t.Type.Equals(propertyType, StringComparison.OrdinalIgnoreCase));
                    if (type is { Properties.Count: 0 })
                    {
                        continue;
                    }

                    PropertyInfo p = new PropertyInfo
                    {
                        Key = key,
                        Type = propertyType,
                        TypeInfo = type,
                        Json = property
                    };

                    rootProperties.Add(p);
                }

                TypeInfo rootType = new TypeInfo
                {
                    Properties = rootProperties,
                    Type = "https://docs.smartlydressedgames.com/en/stable/servers/server-configuration.html"
                };

                writer.WriteStartObject("properties"u8);

                StringBuilder sb = new StringBuilder();
                WriteProperties(writer, rootType, sb);

                writer.WriteEndObject();

                writer.WriteEndObject();
            }
            finally
            {
                jsonDoc.Dispose();
            }

            return true;
        }
        catch (IOException ex) when (/* sharing violation: */ ex.HResult is -2147024864 /* Windows */ or 11 /* Unix */)
        {
            Log.LogWarning("Unable to write to file, probably another build is already doing it.");
            return true;
        }
    }

    private static void WriteProperties(Utf8JsonWriter writer, TypeInfo type, StringBuilder sb)
    {
        foreach (PropertyInfo property in type.Properties!)
        {
            int length = property.Key.Length;
            if (sb.Length > 0)
            {
                sb.Append('.');
                ++length;
            }

            string description = null;
            if (property.Json.TryGetProperty("Description"u8, out JsonElement tempElement) && tempElement.ValueKind == JsonValueKind.String)
            {
                description = tempElement.GetString();
            }

            sb.Append(property.Key);

            if (property.TypeInfo?.Properties != null)
            {
                WriteProperties(writer, property.TypeInfo, sb);
                sb.Remove(sb.Length - length, length);
                continue;
            }

            string key = sb.ToString();
            sb.Remove(sb.Length - length, length);
            if (UnoverridableConfigs.Contains(key))
            {
                continue;
            }

            writer.WriteStartObject(key);

            if (property.TypeInfo?.Enum != null)
            {
                if (property.TypeInfo.Enum.TrueForAll(t => string.IsNullOrWhiteSpace(t.desc)))
                {
                    writer.WriteString("type"u8, "string"u8);
                    writer.WriteStartArray("enum"u8);
                    foreach ((string enumVal, _) in property.TypeInfo.Enum)
                    {
                        writer.WriteStringValue(enumVal);
                    }
                }
                else
                {
                    writer.WriteStartArray("anyOf"u8);
                    foreach ((string enumVal, string enumDesc) in property.TypeInfo.Enum)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("const"u8, enumVal);
                        if (!string.IsNullOrWhiteSpace(enumDesc))
                            writer.WriteString("title"u8, enumDesc);
                        writer.WriteEndObject();
                    }
                }
                writer.WriteEndArray();
            }
            else
            {
                writer.WritePropertyName("type"u8);
                switch (property.Type)
                {
                    case "Boolean":
                    case "Flag":
                    case "BooleanOrFlag":
                        writer.WriteStringValue("boolean"u8);
                        break;

                    case "Float32":
                        writer.WriteStringValue("number"u8);
                        float minimumR32 = GetMinimum(property.Json, static e => e.GetSingle(), float.NaN, out bool isExclusive);
                        if (!float.IsNaN(minimumR32))
                            writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumR32);
                        float maximumR32 = GetMaximum(property.Json, static e => e.GetSingle(), float.NaN, out isExclusive);
                        if (!float.IsNaN(maximumR32))
                            writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumR32);
                        break;
                    case "Float64":
                        writer.WriteStringValue("number"u8);
                        double minimumR64 = GetMinimum(property.Json, static e => e.GetDouble(), double.NaN, out isExclusive);
                        if (!double.IsNaN(minimumR64))
                            writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumR64);
                        double maximumR64 = GetMaximum(property.Json, static e => e.GetDouble(), double.NaN, out isExclusive);
                        if (!double.IsNaN(maximumR64))
                            writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumR64);
                        break;
                    case "Float128":
                        writer.WriteStringValue("number"u8);
                        decimal? minimumR128 = GetMinimum<decimal?>(property.Json, static e => e.GetDecimal(), null, out isExclusive);
                        if (minimumR128.HasValue)
                            writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumR128.Value);
                        decimal? maximumR128 = GetMaximum<decimal?>(property.Json, static e => e.GetDecimal(), null, out isExclusive);
                        if (maximumR128.HasValue)
                            writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumR128.Value);
                        break;

                    case "UInt32":
                        writer.WriteStringValue("integer"u8);
                        uint minimumU32 = GetMinimum(property.Json, static e => e.GetUInt32(), uint.MinValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumU32);
                        uint maximumU32 = GetMaximum(property.Json, static e => e.GetUInt32(), uint.MaxValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumU32);
                        break;

                    case "Int32":
                        writer.WriteStringValue("integer"u8);
                        int minimumI32 = GetMinimum(property.Json, static e => e.GetInt32(), int.MinValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumI32);
                        int maximumI32 = GetMaximum(property.Json, static e => e.GetInt32(), int.MaxValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumI32);
                        break;

                    case "String":
                        writer.WriteStringValue("string"u8);
                        break;

                    case "Url":
                        writer.WriteStringValue("string"u8);
                        writer.WriteString("format"u8, "uri"u8);
                        break;

                    case "Path":
                        writer.WriteStringValue("string"u8);
                        writer.WriteString("format"u8, "uri-reference"u8);
                        break;

                    case "Character":
                        writer.WriteStringValue("string"u8);
                        writer.WriteNumber("maxLength"u8, 1);
                        writer.WriteNumber("minLength"u8, 1);
                        break;

                    case "Int8":
                        writer.WriteStringValue("integer"u8);
                        sbyte minimumI8 = GetMinimum(property.Json, static e => e.GetSByte(), sbyte.MinValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumI8);
                        sbyte maximumI8 = GetMaximum(property.Json, static e => e.GetSByte(), sbyte.MaxValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumI8);
                        break;

                    case "Int16":
                        writer.WriteStringValue("integer"u8);
                        short minimumI16 = GetMinimum(property.Json, static e => e.GetInt16(), short.MinValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumI16);
                        short maximumI16 = GetMaximum(property.Json, static e => e.GetInt16(), short.MaxValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumI16);
                        break;

                    case "Int64":
                        writer.WriteStringValue("integer"u8);
                        long minimumI64 = GetMinimum(property.Json, static e => e.GetInt64(), long.MinValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumI64);
                        long maximumI64 = GetMaximum(property.Json, static e => e.GetInt64(), long.MaxValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumI64);
                        break;

                    case "UInt8":
                        writer.WriteStringValue("integer"u8);
                        byte minimumU8 = GetMinimum(property.Json, static e => e.GetByte(), byte.MinValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumU8);
                        byte maximumU8 = GetMaximum(property.Json, static e => e.GetByte(), byte.MaxValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumU8);
                        break;

                    case "UInt16":
                        writer.WriteStringValue("integer"u8);
                        ushort minimumU16 = GetMinimum(property.Json, static e => e.GetUInt16(), ushort.MinValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumU16);
                        ushort maximumU16 = GetMaximum(property.Json, static e => e.GetUInt16(), ushort.MaxValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumU16);
                        break;

                    case "UInt64":
                        writer.WriteStringValue("integer"u8);
                        ulong minimumU64 = GetMinimum(property.Json, static e => e.GetUInt64(), ulong.MinValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumU64);
                        ulong maximumU64 = GetMaximum(property.Json, static e => e.GetUInt64(), ulong.MaxValue, out isExclusive);
                        writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumU64);
                        break;

                    default:
                        writer.WriteStartArray();
                        writer.WriteStringValue("string"u8);
                        writer.WriteStringValue("number"u8);
                        writer.WriteStringValue("object"u8);
                        writer.WriteStringValue("array"u8);
                        writer.WriteStringValue("boolean"u8);
                        writer.WriteEndArray();
                        break;
                }
            }

            if (!string.IsNullOrWhiteSpace(description))
            {
                writer.WriteString("description"u8, description);
            }

            writer.WriteEndObject();
        }
    }

    private static T GetMinimum<T>(JsonElement root, Func<JsonElement, T> getTyped, T defaultValue, out bool isExclusive)
    {
        if (root.TryGetProperty("Minimum"u8, out JsonElement element))
        {
            if (element.ValueKind == JsonValueKind.Number)
            {
                isExclusive = false;
                try
                {
                    return getTyped(element);
                }
                catch (FormatException)
                {
                    return defaultValue;
                }
            }
        }
        else if (root.TryGetProperty("MinimumExclusive", out element))
        {
            if (element.ValueKind == JsonValueKind.Number)
            {
                isExclusive = true;
                try
                {
                    return getTyped(element);
                }
                catch (FormatException)
                {
                    return defaultValue;
                }
            }
        }

        isExclusive = false;
        return defaultValue;
    }

    private static T GetMaximum<T>(JsonElement root, Func<JsonElement, T> getTyped, T defaultValue, out bool isExclusive)
    {
        if (root.TryGetProperty("Maximum"u8, out JsonElement element))
        {
            if (element.ValueKind == JsonValueKind.Number)
            {
                isExclusive = false;
                try
                {
                    return getTyped(element);
                }
                catch (FormatException)
                {
                    return defaultValue;
                }
            }
        }
        else if (root.TryGetProperty("MaximumExclusive", out element))
        {
            if (element.ValueKind == JsonValueKind.Number)
            {
                isExclusive = true;
                try
                {
                    return getTyped(element);
                }
                catch (FormatException)
                {
                    return defaultValue;
                }
            }
        }

        isExclusive = false;
        return defaultValue;
    }

    private class TypeInfo
    {
        public string Type;
        public JsonElement Json;
        public List<PropertyInfo> Properties;
        public List<(string value, string desc)> Enum;
    }

    private class PropertyInfo
    {
        public string Key;
        public string Type;
        public TypeInfo TypeInfo;
        public JsonElement Json;
    }
}