using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace UnturnedDat.MSBuildTasks;

internal static class ConfigDataUtils
{
    [Flags]
    internal enum GatherTypeInfoOptions
    {
        ModeSpecificOnly = 1,
        ReadDefaults = 2,
        UseVariableAsKey = 4,
        ExcludeDeprecated = 8
    }

    internal static ConfigDataTypeInfo GatherTypeInfo(JsonDocument jsonDoc, List<ConfigDataTypeInfo> types, GatherTypeInfoOptions options = 0)
    {
        JsonElement typeArray = jsonDoc.RootElement.GetProperty("Types"u8);
        foreach (JsonElement type in typeArray.EnumerateArray())
        {
            string typeName = type.GetProperty("Type"u8).GetString();
            types.Add(new ConfigDataTypeInfo { Type = typeName, Json = type });
        }

        foreach (ConfigDataTypeInfo t in types)
        {
            if (t.Json.TryGetProperty("Properties"u8, out JsonElement propertiesArray) && propertiesArray.ValueKind == JsonValueKind.Array)
            {
                t.Properties ??= new List<ConfigDataPropertyInfo>(propertiesArray.GetArrayLength());

                // only include types from ModeConfigData, not ConfigData
                t.IsModeSpecific = t.Json.TryGetProperty("IsModeSpecific"u8, out JsonElement imsElement) && imsElement.ValueKind == JsonValueKind.True;

                if ((options & GatherTypeInfoOptions.ModeSpecificOnly) != 0 && !t.IsModeSpecific)
                    continue;

                foreach (JsonElement property in propertiesArray.EnumerateArray())
                {
                    ConfigDataPropertyInfo p = ReadProperty(property, options, types);
                    if (p != null)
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

        List<ConfigDataPropertyInfo> rootProperties = new List<ConfigDataPropertyInfo>(propertyArray.GetArrayLength());

        foreach (JsonElement property in propertyArray.EnumerateArray())
        {
            ConfigDataPropertyInfo p = ReadProperty(property, options, types);
            if (p != null)
                rootProperties.Add(p);
        }

        return new ConfigDataTypeInfo
        {
            Properties = rootProperties,
            Type = "https://docs.smartlydressedgames.com/en/stable/servers/server-configuration.html"
        };
    }

    private static ConfigDataPropertyInfo ReadProperty(JsonElement property, GatherTypeInfoOptions options, List<ConfigDataTypeInfo> types)
    {
        string propertyType = ReadPropertyType(property, out bool isList);
        if (propertyType == null)
            return null;

        if ((options & GatherTypeInfoOptions.ExcludeDeprecated) != 0 && property.TryGetProperty("Deprecated"u8, out JsonElement depElem) && depElem.ValueKind == JsonValueKind.True)
            return null;

        string key = property.GetProperty("Key"u8).GetString();
        if ((options & GatherTypeInfoOptions.UseVariableAsKey) != 0 && property.TryGetProperty("Variable"u8, out JsonElement varElem) && varElem.ValueKind == JsonValueKind.String)
        {
            key = varElem.GetString()!;
        }

        ConfigDataTypeInfo type = types.Find(t => t.Type.Equals(propertyType, StringComparison.OrdinalIgnoreCase));
        if ((options & GatherTypeInfoOptions.ModeSpecificOnly) != 0 && type is { Properties.Count: 0 })
            return null;

        ConfigDataPropertyInfo p = new ConfigDataPropertyInfo
        {
            Key = key,
            Type = propertyType,
            TypeInfo = type,
            Json = property,
            TypeIsList = isList
        };

        if ((options & GatherTypeInfoOptions.ReadDefaults) != 0)
        {
            if (property.TryGetProperty("DefaultValue"u8, out JsonElement defaultValueElement))
                p.Default = ReadObjectValue(propertyType, isList, defaultValueElement);
        }

        return p;
    }

    private static string ReadPropertyType(JsonElement property, out bool isList)
    {
        JsonElement typeElement = property.GetProperty("Type"u8);
        isList = false;
        if (typeElement.ValueKind == JsonValueKind.Object)
        {
            JsonElement typeName = typeElement.GetProperty("Type"u8);
            if (typeName.ValueKind != JsonValueKind.String)
                return null;

            if (typeName.ValueEquals("List"u8))
            {
                isList = true;
                typeName = typeElement.GetProperty("ElementType"u8);
                if (typeName.ValueKind != JsonValueKind.String)
                    return null;
            }

            typeElement = typeName;
        }

        return typeElement.GetString();
    }

    private static object ReadObjectValue(string type, bool typeIsList, JsonElement e)
    {
        const DateTimeStyles dtStyles = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal | DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.NoCurrentDateDefault;

        switch (e.ValueKind)
        {
            case JsonValueKind.Null:
                return DBNull.Value;

            case JsonValueKind.True:
                return true;

            case JsonValueKind.False:
                return false;

            case JsonValueKind.String:
                string str;
                switch (type)
                {
                    case "TimeSpan":
                        str = e.GetString();
                        if (TimeSpan.TryParse(str, CultureInfo.InvariantCulture, out TimeSpan ts))
                            return ts;

                        return null;

                    case "DateTime":
                        str = e.GetString();
                        if (DateTime.TryParse(str, CultureInfo.InvariantCulture, dtStyles, out DateTime dt))
                            return dt;

                        return null;

                    case "DateTimeOffset":
                        str = e.GetString();
                        if (DateTimeOffset.TryParse(str, CultureInfo.InvariantCulture, dtStyles, out DateTimeOffset dto))
                            return dto;

                        return null;

                    case "Character":
                        str = e.GetString();
                        if (str is { Length: 1 })
                            return str[0];

                        return null;

                    case "Guid":
                    case "AssetReference":
                    case "AssetReferenceString":
                    case "LegacyAssetReferenceString":
                    case "BcAssetReference":
                    case "BcAssetReferenceString":
                        if (e.TryGetGuid(out Guid guid))
                            return guid;

                        str = e.GetString();
                        if (Guid.TryParse(str, out guid))
                            return guid;

                        return null;

                    default:
                        return e.GetString();
                }


            case JsonValueKind.Number:
                switch (type)
                {
                    case "Boolean":
                    case "Flag":
                    case "BooleanOrFlag":
                        if (e.TryGetDouble(out double d))
                            return d != 0;
                        return null;

                    case "Float32":
                        if (e.TryGetSingle(out float f))
                            return f;
                        return null;

                    case "Float64":
                        if (e.TryGetDouble(out d))
                            return d;
                        return null;

                    case "Float128":
                        if (e.TryGetDecimal(out decimal m))
                            return m;
                        return null;

                    case "UInt32":
                        if (e.TryGetUInt32(out uint u4))
                            return u4;
                        return null;

                    case "Int32":
                        if (e.TryGetInt32(out int i4))
                            return i4;
                        return null;

                    case "Character":
                        if (!e.TryGetByte(out byte b) || b >= 10)
                            return null;

                        return (char)(b + '0');

                    case "Int8":
                        if (e.TryGetSByte(out sbyte i1))
                            return i1;
                        return null;

                    case "Int16":
                        if (e.TryGetInt16(out short i2))
                            return i2;
                        return null;

                    case "Int64":
                        if (e.TryGetInt64(out long i8))
                            return i8;
                        return null;

                    case "UInt8":
                        if (e.TryGetByte(out byte u1))
                            return u1;
                        return null;

                    case "UInt16":
                    case "LegacyAssetReference":
                        if (e.TryGetUInt16(out ushort u2))
                            return u2;
                        return null;

                    case "UInt64":
                        if (e.TryGetUInt64(out ulong u8))
                            return u8;
                        return null;

                    default:
                        return e.GetRawText();
                }

            case JsonValueKind.Object:
                if (TryReadDifficultyCondition(e, out Difficulty difficulty))
                {
                    return new ModeDefault
                    {
                        Easy = (difficulty & Difficulty.Easy) != 0,
                        Normal = (difficulty & Difficulty.Normal) != 0,
                        Hard = (difficulty & Difficulty.Hard) != 0
                    };
                }

                if (TryReadDifficultyCase(e, type, typeIsList, out difficulty, out object value))
                {
                    return new ModeDefault
                    {
                        Easy = (difficulty & Difficulty.Easy) != 0 ? value : false,
                        Normal = (difficulty & Difficulty.Normal) != 0 ? value : false,
                        Hard = (difficulty & Difficulty.Hard) != 0 ? value : false
                    };
                }

                return null;

            case JsonValueKind.Array:
                if (typeIsList)
                {
                    object[] objects = new object[e.GetArrayLength()];
                    int index = 0;
                    foreach (JsonElement c in e.EnumerateArray())
                    {
                        objects[index] = ReadObjectValue(type, false, c);
                        if (objects[index] == null)
                            break;

                        ++index;
                    }

                    if (index == objects.Length)
                        return objects;
                }

                ModeDefault modeDefault = new ModeDefault();
                Difficulty alreadyApplied = 0;
                foreach (JsonElement c in e.EnumerateArray())
                {
                    if (!TryReadDifficultyCase(c, type, typeIsList, out difficulty, out value))
                    {
                        return null;
                    }

                    if ((difficulty & Difficulty.Easy) != 0 && (alreadyApplied & Difficulty.Easy) == 0)
                    {
                        modeDefault.Easy = value;
                        alreadyApplied |= Difficulty.Easy;
                    }
                    if ((difficulty & Difficulty.Normal) != 0 && (alreadyApplied & Difficulty.Normal) == 0)
                    {
                        modeDefault.Normal = value;
                        alreadyApplied |= Difficulty.Normal;
                    }
                    if ((difficulty & Difficulty.Hard) != 0 && (alreadyApplied & Difficulty.Hard) == 0)
                    {
                        modeDefault.Hard = value;
                        alreadyApplied |= Difficulty.Hard;
                    }
                }

                if (modeDefault.Easy == null || modeDefault.Normal == null || modeDefault.Hard == null)
                    return null;

                return modeDefault;

            default:
                return null;
        }
    }

    private static bool TryReadDifficultyCase(JsonElement obj, string type, bool typeIsList, out Difficulty difficulty, out object value)
    {
        difficulty = 0;
        value = null;

        if (obj.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (obj.TryGetProperty("Or"u8, out JsonElement orList) && orList.ValueKind == JsonValueKind.Array)
        {
            if (orList.GetArrayLength() == 0)
                return false;

            difficulty = 0;
            foreach (JsonElement orCond in orList.EnumerateArray())
            {
                if (!TryReadDifficultyCondition(orCond, out Difficulty diff))
                    return false;

                difficulty |= diff;
            }
        }
        else if (obj.TryGetProperty("And"u8, out JsonElement andList) && andList.ValueKind == JsonValueKind.Array)
        {
            if (andList.GetArrayLength() == 0)
                return false;

            difficulty = Difficulty.Hard | Difficulty.Normal | Difficulty.Easy;
            foreach (JsonElement orCond in orList.EnumerateArray())
            {
                if (!TryReadDifficultyCondition(orCond, out Difficulty diff))
                    return false;

                difficulty &= diff;
            }
        }
        else if (obj.TryGetProperty("Case"u8, out JsonElement caseObj))
        {
            if (!TryReadDifficultyCondition(caseObj, out difficulty))
                return false;
        }
        else
        {
            difficulty = Difficulty.Easy | Difficulty.Normal | Difficulty.Hard;
        }

        if (!obj.TryGetProperty("Value"u8, out JsonElement valueElement))
        {
            value = true;
        }
        else
        {
            value = ReadObjectValue(type, typeIsList, valueElement);
            if (value == null)
                return false;
        }

        return true;
    }


    private static bool TryReadDifficultyCondition(JsonElement obj, out Difficulty difficulty)
    {
        difficulty = 0;

        if (obj.ValueKind != JsonValueKind.Object)
            return false;

        if (!obj.TryGetProperty("Variable"u8, out JsonElement prop) ||
            !obj.TryGetProperty("Operation"u8, out JsonElement op) ||
            !obj.TryGetProperty("Comparand"u8, out JsonElement comp))
        {
            return false;
        }

        if (!prop.ValueEquals("#This.Difficulty"u8))
        {
            return false;
        }

        bool isEqual = false;
        if (op.ValueEquals("eq"u8) || op.ValueEquals("eq-i"u8))
            isEqual = true;
        else if (!op.ValueEquals("neq"u8) && !op.ValueEquals("neq-i"u8))
            return false;

        if (comp.ValueEquals("EASY"u8))
            difficulty = Difficulty.Easy;
        else if (comp.ValueEquals("NORMAL"u8))
            difficulty = Difficulty.Normal;
        else if (comp.ValueEquals("HARD"u8))
            difficulty = Difficulty.Hard;
        else
            return false;

        if (!isEqual)
            difficulty = ~difficulty;

        return true;
    }

    internal static void WriteObjectSchemaProperties(Utf8JsonWriter writer, ConfigDataTypeInfo typeInfo, Difficulty mode)
    {
        if (typeInfo.Properties == null)
            throw new InvalidOperationException();

        writer.WriteString("type"u8, "object"u8);
        writer.WriteStartObject("properties"u8);

        List<string> required = null;

        foreach (ConfigDataPropertyInfo subProp in typeInfo.Properties)
        {
            writer.WriteStartObject(subProp.Key);

            WritePropertySchemaProperties(writer, subProp, mode);

            writer.WriteEndObject();
            if (subProp.Json.TryGetProperty("Required"u8, out JsonElement reqElem) && reqElem.ValueKind == JsonValueKind.True)
            {
                required ??= new List<string>();
                required.Add(subProp.Key);
            }
        }

        writer.WriteEndObject();

        writer.WriteBoolean("additionalProperties"u8, false);

        if (required != null)
        {
            writer.WriteStartArray("required");
            foreach (string req in required)
                writer.WriteStringValue(req);
            writer.WriteEndArray();
        }
    }

    internal static void WritePropertySchemaProperties(Utf8JsonWriter writer, ConfigDataPropertyInfo property, Difficulty mode)
    {
        if (property.TypeInfo?.Properties != null)
        {
            if (property.TypeIsList)
            {
                writer.WriteString("type"u8, "array"u8);
                writer.WriteStartObject("items"u8);
                WriteObjectSchemaProperties(writer, property.TypeInfo, mode);
                writer.WriteEndObject();
            }
            else
            {
                WriteObjectSchemaProperties(writer, property.TypeInfo, mode);
            }
        }
        else if (property.TypeInfo?.Enum != null)
        {
            if (property.TypeIsList)
            {
                writer.WriteString("type"u8, "array"u8);
                writer.WriteStartObject("items"u8);
            }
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
                        writer.WriteString("description"u8, enumDesc);
                    writer.WriteEndObject();
                }
            }

            writer.WriteEndArray();

            object defValue = property.GetDefault(mode);
            if (property.TypeIsList)
            {
                writer.WriteEndObject();
                if (defValue is Array array)
                {
                    writer.WriteStartArray("default"u8);
                    for (int i = 0; i < array.Length; ++i)
                    {
                        string arrayVal = array.GetValue(i)?.ToString();
                        (string value, _) = property.TypeInfo.Enum.Find(x => string.Equals(x.value, arrayVal, StringComparison.OrdinalIgnoreCase));
                        if (value != null)
                        {
                            writer.WriteStringValue(value);
                        }
                    }
                    writer.WriteEndArray();
                }
            }
            else if (defValue?.ToString() is { } val)
            {
                (string value, _) = property.TypeInfo.Enum.Find(x => string.Equals(x.value, val, StringComparison.OrdinalIgnoreCase));
                if (value != null)
                {
                    writer.WriteString("default"u8, value);
                }
            }
        }
        else
        {
            writer.WritePropertyName("type"u8);
            if (property.TypeIsList)
            {
                writer.WriteStringValue("array"u8);
                writer.WriteStartObject("items"u8);
                writer.WritePropertyName("type"u8);
            }
            switch (property.Type)
            {
                case "Boolean":
                case "Flag":
                case "BooleanOrFlag":
                    writer.WriteStringValue("boolean"u8);
                    if (!property.TypeIsList && property.GetDefault(mode) is bool b)
                        writer.WriteBoolean("default"u8, b);
                    break;

                case "Float32":
                    writer.WriteStringValue("number"u8);
                    float minimumR32 = GetMinimum(property.Json, static e => e.GetSingle(), float.NaN, out bool isExclusive);
                    if (!float.IsNaN(minimumR32))
                        writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumR32);
                    float maximumR32 = GetMaximum(property.Json, static e => e.GetSingle(), float.NaN, out isExclusive);
                    if (!float.IsNaN(maximumR32))
                        writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumR32);
                    if (!property.TypeIsList && property.GetDefault(mode) is float f)
                    {
                        writer.WritePropertyName("default"u8);
                        writer.WriteRawValue(f.ToString("0.###", CultureInfo.InvariantCulture));
                    }
                    break;
                case "Float64":
                    writer.WriteStringValue("number"u8);
                    double minimumR64 = GetMinimum(property.Json, static e => e.GetDouble(), double.NaN, out isExclusive);
                    if (!double.IsNaN(minimumR64))
                        writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumR64);
                    double maximumR64 = GetMaximum(property.Json, static e => e.GetDouble(), double.NaN, out isExclusive);
                    if (!double.IsNaN(maximumR64))
                        writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumR64);
                    if (!property.TypeIsList && property.GetDefault(mode) is double d)
                    {
                        writer.WritePropertyName("default"u8);
                        writer.WriteRawValue(d.ToString("0.#####", CultureInfo.InvariantCulture));
                    }
                    break;
                case "Float128":
                    writer.WriteStringValue("number"u8);
                    decimal? minimumR128 = GetMinimum<decimal?>(property.Json, static e => e.GetDecimal(), null, out isExclusive);
                    if (minimumR128.HasValue)
                        writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumR128.Value);
                    decimal? maximumR128 = GetMaximum<decimal?>(property.Json, static e => e.GetDecimal(), null, out isExclusive);
                    if (maximumR128.HasValue)
                        writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumR128.Value);
                    if (!property.TypeIsList && property.GetDefault(mode) is decimal m)
                        writer.WriteNumber("default"u8, m);
                    break;

                case "UInt32":
                    writer.WriteStringValue("integer"u8);
                    uint minimumU32 = GetMinimum(property.Json, static e => e.GetUInt32(), uint.MinValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumU32);
                    uint maximumU32 = GetMaximum(property.Json, static e => e.GetUInt32(), uint.MaxValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumU32);
                    if (!property.TypeIsList && property.GetDefault(mode) is uint u4)
                        writer.WriteNumber("default"u8, u4);
                    break;

                case "Int32":
                    writer.WriteStringValue("integer"u8);
                    int minimumI32 = GetMinimum(property.Json, static e => e.GetInt32(), int.MinValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumI32);
                    int maximumI32 = GetMaximum(property.Json, static e => e.GetInt32(), int.MaxValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumI32);
                    if (!property.TypeIsList && property.GetDefault(mode) is int i4)
                        writer.WriteNumber("default"u8, i4);
                    break;

                case "String":
                    writer.WriteStringValue("string"u8);
                    if (!property.TypeIsList && property.GetDefault(mode)?.ToString() is { } str1)
                        writer.WriteString("default"u8, str1);
                    break;

                case "Url":
                    writer.WriteStringValue("string"u8);
                    writer.WriteString("format"u8, "uri"u8);
                    if (!property.TypeIsList && property.GetDefault(mode)?.ToString() is { } str2)
                        writer.WriteString("default"u8, str2);
                    break;

                case "Path":
                    writer.WriteStringValue("string"u8);
                    writer.WriteString("format"u8, "uri-reference"u8);
                    if (!property.TypeIsList && property.GetDefault(mode)?.ToString() is { } str3)
                        writer.WriteString("default"u8, str3);
                    break;

                case "Character":
                    writer.WriteStringValue("string"u8);
                    writer.WriteNumber("maxLength"u8, 1);
                    writer.WriteNumber("minLength"u8, 1);
                    if (!property.TypeIsList && property.GetDefault(mode)?.ToString() is { Length: 1 } c)
                        writer.WriteString("default"u8, c);
                    break;

                case "Int8":
                    writer.WriteStringValue("integer"u8);
                    sbyte minimumI8 = GetMinimum(property.Json, static e => e.GetSByte(), sbyte.MinValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumI8);
                    sbyte maximumI8 = GetMaximum(property.Json, static e => e.GetSByte(), sbyte.MaxValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumI8);
                    if (!property.TypeIsList && property.GetDefault(mode) is sbyte i1)
                        writer.WriteNumber("default"u8, i1);
                    break;

                case "Int16":
                    writer.WriteStringValue("integer"u8);
                    short minimumI16 = GetMinimum(property.Json, static e => e.GetInt16(), short.MinValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumI16);
                    short maximumI16 = GetMaximum(property.Json, static e => e.GetInt16(), short.MaxValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumI16);
                    if (!property.TypeIsList && property.GetDefault(mode) is short i2)
                        writer.WriteNumber("default"u8, i2);
                    break;

                case "Int64":
                    writer.WriteStringValue("integer"u8);
                    long minimumI64 = GetMinimum(property.Json, static e => e.GetInt64(), long.MinValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumI64);
                    long maximumI64 = GetMaximum(property.Json, static e => e.GetInt64(), long.MaxValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumI64);
                    if (!property.TypeIsList && property.GetDefault(mode) is long i8)
                        writer.WriteNumber("default"u8, i8);
                    break;

                case "UInt8":
                    writer.WriteStringValue("integer"u8);
                    byte minimumU8 = GetMinimum(property.Json, static e => e.GetByte(), byte.MinValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumU8);
                    byte maximumU8 = GetMaximum(property.Json, static e => e.GetByte(), byte.MaxValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumU8);
                    if (!property.TypeIsList && property.GetDefault(mode) is byte u1)
                        writer.WriteNumber("default"u8, u1);
                    break;

                case "UInt16":
                    writer.WriteStringValue("integer"u8);
                    ushort minimumU16 = GetMinimum(property.Json, static e => e.GetUInt16(), ushort.MinValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumU16);
                    ushort maximumU16 = GetMaximum(property.Json, static e => e.GetUInt16(), ushort.MaxValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumU16);
                    if (!property.TypeIsList && property.GetDefault(mode) is ushort u2)
                        writer.WriteNumber("default"u8, u2);
                    break;

                case "UInt64":
                    writer.WriteStringValue("integer"u8);
                    ulong minimumU64 = GetMinimum(property.Json, static e => e.GetUInt64(), ulong.MinValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMinimum"u8 : "minimum"u8, minimumU64);
                    ulong maximumU64 = GetMaximum(property.Json, static e => e.GetUInt64(), ulong.MaxValue, out isExclusive);
                    writer.WriteNumber(isExclusive ? "exclusiveMaximum"u8 : "maximum"u8, maximumU64);
                    if (!property.TypeIsList && property.GetDefault(mode) is ulong u8)
                        writer.WriteNumber("default"u8, u8);
                    break;

                case "DateTime":
                    writer.WriteStringValue("string"u8);
                    if (!property.TypeIsList && property.GetDefault(mode) is DateTime dt)
                    {
                        writer.WritePropertyName("default"u8);
                        WriteObjectGeneric(writer, dt);
                    }
                    break;

                case "DateTimeOffset":
                    writer.WriteStringValue("string"u8);
                    if (!property.TypeIsList && property.GetDefault(mode) is DateTimeOffset dto)
                    {
                        writer.WritePropertyName("default"u8);
                        WriteObjectGeneric(writer, dto);
                    }
                    break;

                case "TimeSpan":
                    writer.WriteStringValue("string"u8);
                    if (!property.TypeIsList && property.GetDefault(mode) is TimeSpan ts)
                        writer.WriteString("default"u8, ts.ToString("g", CultureInfo.InvariantCulture));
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

            if (property.TypeIsList)
            {
                writer.WriteEndObject();
                object defValue = property.GetDefault(mode);
                if (defValue is Array or DBNull)
                {
                    writer.WritePropertyName("default"u8);
                    WriteObjectGeneric(writer, defValue);
                }
            }
        }

        string description = null;
        if (property.Json.TryGetProperty("Description"u8, out JsonElement tempElement) && tempElement.ValueKind == JsonValueKind.String)
        {
            description = tempElement.GetString();
        }

        if (!string.IsNullOrWhiteSpace(description))
        {
            writer.WriteString("description"u8, description);
        }
    }

    private static void WriteObjectGeneric(Utf8JsonWriter writer, object value)
    {
        if (value is null or DBNull)
        {
            writer.WriteNullValue();
        }
        else if (value is Array array)
        {
            writer.WriteStartArray();
            for (int i = 0; i < array.Length; ++i)
            {
                WriteObjectGeneric(writer, array.GetValue(i));
            }
            writer.WriteEndArray();
        }
        else if (value is IConvertible c)
        {
            TypeCode typeCode = c.GetTypeCode();
            switch (typeCode)
            {
                case TypeCode.Empty:
                case TypeCode.Object:
                case TypeCode.DBNull:
                case (TypeCode)17:
                default:
                    writer.WriteNullValue();
                    break;
                case TypeCode.Boolean:
                    writer.WriteBooleanValue((bool)value);
                    break;
                case TypeCode.Char:
                    writer.WriteStringValue(value.ToString());
                    break;
                case TypeCode.SByte:
                    writer.WriteNumberValue((sbyte)value);
                    break;
                case TypeCode.Byte:
                    writer.WriteNumberValue((byte)value);
                    break;
                case TypeCode.Int16:
                    writer.WriteNumberValue((short)value);
                    break;
                case TypeCode.UInt16:
                    writer.WriteNumberValue((ushort)value);
                    break;
                case TypeCode.Int32:
                    writer.WriteNumberValue((int)value);
                    break;
                case TypeCode.UInt32:
                    writer.WriteNumberValue((uint)value);
                    break;
                case TypeCode.Int64:
                    writer.WriteNumberValue((long)value);
                    break;
                case TypeCode.UInt64:
                    writer.WriteNumberValue((ulong)value);
                    break;
                case TypeCode.Single:
                    writer.WriteNumberValue((float)value);
                    break;
                case TypeCode.Double:
                    writer.WriteNumberValue((double)value);
                    break;
                case TypeCode.Decimal:
                    writer.WriteNumberValue((decimal)value);
                    break;
                case TypeCode.DateTime:
                    DateTime dt = (DateTime)value;
                    if (dt is { Year: 1, Month: 1, Day: 1 })
                        writer.WriteStringValue(dt.ToString(dt.Second == 0 ? "hh:mm tt" : "hh:mm:ss tt", CultureInfo.InvariantCulture));
                    else
                        writer.WriteStringValue(dt);
                    break;
                case TypeCode.String:
                    writer.WriteStringValue((string)value);
                    break;
            }
        }
        else
        {
            switch (value)
            {
                case Guid g:
                    writer.WriteStringValue(g);
                    break;

                case DateTimeOffset dto:
                    writer.WriteStringValue(dto);
                    break;

                case TimeSpan ts:
                    writer.WriteStringValue(
                        ts.ToString(ts.Days == 0 ? @"hh\:mm\:ss" : @"dd\.hh\:mm\:ss", CultureInfo.InvariantCulture)
                    );
                    break;

                default:
                    writer.WriteStringValue(value.ToString());
                    break;
            }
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
}

internal class ConfigDataTypeInfo
{
    internal string Type;
    internal JsonElement Json;
    internal bool IsModeSpecific;
    internal List<ConfigDataPropertyInfo> Properties;
    internal List<(string value, string desc)> Enum;
}

internal class ConfigDataPropertyInfo
{
    internal string Key;
    internal string Type;
    internal bool TypeIsList;
    internal ConfigDataTypeInfo TypeInfo;
    internal JsonElement Json;
    internal object Default;
    internal object GetDefault(Difficulty mode)
    {
        object def = Default is ModeDefault d ? d.GetValue(mode) : Default;
        return def is DBNull ? null : def;
    }
}

[Flags]
internal enum Difficulty
{
    Easy = 1,
    Normal = 2,
    Hard = 4
}

internal class ModeDefault
{
    public object Easy, Normal, Hard;

    public object GetValue(Difficulty difficulty)
    {
        ModeDefault d = this;
        while (true)
        {
            object v;
            if ((difficulty & Difficulty.Easy) != 0)
                v = d.Easy;
            else if ((difficulty & Difficulty.Normal) != 0)
                v = d.Normal;
            else if ((difficulty & Difficulty.Hard) != 0)
                v = d.Hard;
            else return null;
            d = v as ModeDefault;
            if (d == null || d == this)
                return v;
        }
    }
}