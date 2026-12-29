using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace UnturnedDat.MSBuildTasks;

/// <summary>
/// Writes all values from the mode config asset spec schema to a JSON schema file.
/// </summary>
public class WriteLegacyPlayConfigSchema : Task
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

    private const ConfigDataUtils.GatherTypeInfoOptions Options = ConfigDataUtils.GatherTypeInfoOptions.ReadDefaults
                                                                  | ConfigDataUtils.GatherTypeInfoOptions.UseVariableAsKey
                                                                  | ConfigDataUtils.GatherTypeInfoOptions.ExcludeDeprecated;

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
            writer.WriteString("$schema"u8, "https://json-schema.org/draft/2020-12/schema"u8);
            writer.WriteString("$id"u8, Id);
            writer.WriteString("title"u8, Name);
            writer.WriteString("description"u8, Description);
            writer.WriteString("type"u8, "object"u8);

            List<ConfigDataTypeInfo> types = [];

            try
            {
                ConfigDataTypeInfo rootType = ConfigDataUtils.GatherTypeInfo(jsonDoc, types, Options);

                // Version property isn't a thing for the JSON version
                int verIndex = rootType.Properties.FindIndex(x => x.Key == "Version");
                if (verIndex >= 0)
                    rootType.Properties.RemoveAt(verIndex);

                writer.WriteStartObject("properties"u8);

                WriteRootProperties(writer, rootType, 0);

                WriteDifficulty(writer, rootType, "Easy"u8, "Configuration applied when the game is set to Easy mode."u8, Difficulty.Easy);
                WriteDifficulty(writer, rootType, "Normal"u8, "Configuration applied when the game is set to Normal mode."u8, Difficulty.Normal);
                WriteDifficulty(writer, rootType, "Hard"u8, "Configuration applied when the game is set to Hard mode."u8, Difficulty.Hard);

                writer.WriteEndObject();

                writer.WriteBoolean("additionalProperties"u8, false);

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

    private static void WriteDifficulty(Utf8JsonWriter writer, ConfigDataTypeInfo rootType, ReadOnlySpan<byte> mode, ReadOnlySpan<byte> desc, Difficulty difficulty)
    {
        writer.WriteStartObject(mode);

        writer.WriteString("type"u8, "object"u8);
        writer.WriteString("description"u8, desc);

        writer.WriteStartObject("properties"u8);
        
        WriteRootProperties(writer, rootType, difficulty);
        
        writer.WriteEndObject();

        writer.WriteEndObject();
    }

    private static void WriteRootProperties(Utf8JsonWriter writer, ConfigDataTypeInfo type, Difficulty mode)
    {
        bool modeConfigSetting = mode != 0;

        foreach (ConfigDataPropertyInfo property in type.Properties!)
        {
            bool isModeSpecific = property.TypeInfo is { Properties: not null, IsModeSpecific: true }
                                  || property.Json.TryGetProperty("IsModeSpecific"u8, out JsonElement ims) && ims.ValueKind == JsonValueKind.True;

            if (modeConfigSetting != isModeSpecific)
            {
                continue;
            }

            writer.WriteStartObject(property.Key);

            ConfigDataUtils.WritePropertySchemaProperties(writer, property, mode);

            writer.WriteEndObject();
        }
    }
}