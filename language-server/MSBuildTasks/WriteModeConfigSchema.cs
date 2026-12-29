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

            List<ConfigDataTypeInfo> types = [];

            try
            {
                ConfigDataTypeInfo rootType = ConfigDataUtils.GatherTypeInfo(jsonDoc, types, ConfigDataUtils.GatherTypeInfoOptions.ModeSpecificOnly);

                writer.WriteStartObject("properties"u8);

                StringBuilder sb = new StringBuilder();
                WriteProperties(writer, rootType, sb);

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

    private static void WriteProperties(Utf8JsonWriter writer, ConfigDataTypeInfo type, StringBuilder sb)
    {
        foreach (ConfigDataPropertyInfo property in type.Properties!)
        {
            int length = property.Key.Length;
            if (sb.Length > 0)
            {
                sb.Append('.');
                ++length;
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

            ConfigDataUtils.WritePropertySchemaProperties(writer, property, 0);

            writer.WriteEndObject();
        }
    }
}