using System;
using System.Text.Json;

namespace UnturnedDat.Data.Files;

/// <summary>
/// Range of a selection in a file.
/// </summary>
public struct FileRange : IEquatable<FileRange>, IComparable<FileRange>, IComparable
{
    /// <summary>
    /// First character in the selection (inclusive).
    /// </summary>
    public FilePosition Start;

    /// <summary>
    /// Last character in the selection (inclusive).
    /// </summary>
    public FilePosition End;

    public FileRange() { }

    public FileRange(FilePosition start, FilePosition end)
    {
        Start = start;
        End = end;
    }

    public FileRange(int startLine, int startCharacter, int endLine, int endCharacter)
    {
        Start.Line = startLine;
        Start.Character = startCharacter;
        End.Line = endLine;
        End.Character = endCharacter;
    }

    /// <inheritdoc />
    public override string ToString() => $"{Start} - {End}";

    public void WriteToJson(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();

        writer.WriteStartObject("start"u8);
        writer.WriteNumber("line"u8, Start.Line - 1);
        writer.WriteNumber("character"u8, Start.Character - 1);
        writer.WriteEndObject();

        writer.WriteStartObject("end"u8);
        writer.WriteNumber("line"u8, End.Line - 1);
        writer.WriteNumber("character"u8, End.Character);
        writer.WriteEndObject();

        writer.WriteEndObject();
    }

    public static bool TryParseFromJson(in JsonElement obj, out FileRange range)
    {
        if (obj.ValueKind != JsonValueKind.Object
            || !obj.TryGetProperty("start"u8, out JsonElement startObj)
            || startObj.ValueKind != JsonValueKind.Object
            || !obj.TryGetProperty("end"u8, out JsonElement endObj)
            || endObj.ValueKind != JsonValueKind.Object
            || !startObj.TryGetProperty("line"u8, out JsonElement startLineObj)
            || startLineObj.ValueKind != JsonValueKind.Number
            || !startLineObj.TryGetInt32(out range.Start.Line)
            || !startObj.TryGetProperty("character"u8, out JsonElement startCharObj)
            || startCharObj.ValueKind != JsonValueKind.Number
            || !startLineObj.TryGetInt32(out range.Start.Character)
            || !startObj.TryGetProperty("line"u8, out JsonElement endLineObj)
            || endLineObj.ValueKind != JsonValueKind.Number
            || !startLineObj.TryGetInt32(out range.End.Line)
            || !endObj.TryGetProperty("character"u8, out JsonElement endCharObj)
            || endCharObj.ValueKind != JsonValueKind.Number
            || !startLineObj.TryGetInt32(out range.End.Character))
        {
            range = default;
            return false;
        }

        ++range.Start.Line;
        ++range.Start.Character;
        ++range.End.Line;
        return range.Start is { Line: > 0, Character: > 0 } && range.End is { Line: > 0, Character: > 0 };
    }

    public void Deconstruct(out FilePosition start, out FilePosition end)
    {
        start = Start;
        end = End;
    }

    public void Deconstruct(out int startLine, out int startCharacter, out int endLine, out int endCharacter)
    {
        startLine = Start.Line;
        startCharacter = Start.Character;
        endLine = End.Line;
        endCharacter = End.Character;
    }

    public void Encapsulate(FileRange otherRange) => Encapsulate(in otherRange);
    public void Encapsulate(in FileRange otherRange)
    {
        Start.Line = Math.Min(Start.Line, otherRange.Start.Line);
        Start.Character = Math.Min(Start.Character, otherRange.Start.Character);

        End.Line = Math.Max(End.Line, otherRange.End.Line);
        End.Character = Math.Max(End.Character, otherRange.End.Character);
    }

    public readonly bool Contains(FileRange range) => Contains(in range);
    public readonly bool Contains(in FileRange range)
    {
        return Contains(range.Start) && Contains(range.End);
    }

    public readonly bool Contains(FilePosition position)
    {
        return position.Line >= Start.Line
               && position.Line <= End.Line
               && (position.Line != Start.Line || position.Character >= Start.Character)
               && (position.Line != End.Line || position.Character <= End.Character);
    }

    public readonly bool Overlaps(FileRange range) => Overlaps(in range);
    public readonly bool Overlaps(in FileRange range)
    {
        return Contains(range.Start)
            || Contains(range.End)
            || range.Contains(Start)
            || range.Contains(End);
    }

    /// <inheritdoc />
    public readonly bool Equals(FileRange other)
    {
        return Equals(in other);
    }

    /// <inheritdoc cref="IEquatable{T}" />
    public readonly bool Equals(in FileRange other)
    {
        return Start == other.Start && End == other.End;
    }

    /// <inheritdoc />
    public readonly override bool Equals(object? obj)
    {
        return obj is FileRange fp && Equals(fp);
    }

    /// <inheritdoc />
    public readonly override int GetHashCode()
    {
        ulong a = ((ulong)Start.Line << 32) | (uint)Start.Character;
        ulong b = ((ulong)End.Line << 32) | (uint)End.Character;
        ulong c = ((a << 16) | (a >>> 48)) ^ b;
        return (int)((uint)c ^ (uint)(c >>> 32));
    }

    /// <inheritdoc />
    public readonly int CompareTo(FileRange other)
    {
        int num = Start.CompareTo(other.Start);
        return num == 0 ? End.CompareTo(other.End) : num;
    }

    /// <inheritdoc />
    public readonly int CompareTo(object? obj) => obj is FileRange p ? CompareTo(p) : 1;

    public static bool operator ==(FileRange left, FileRange right) => left.Start == right.Start && left.End == right.End;
    public static bool operator !=(FileRange left, FileRange right) => left.Start != right.Start || left.End != right.End;
    public static bool operator <(FileRange left, FileRange right) => left.Start == right.Start ? left.End < right.End : left.Start < right.Start;
    public static bool operator >(FileRange left, FileRange right) => left.Start == right.Start ? left.End > right.End : left.Start > right.Start;
    public static bool operator <=(FileRange left, FileRange right) => left.Start == right.Start ? left.End <= right.End : left.Start <= right.Start;
    public static bool operator >=(FileRange left, FileRange right) => left.Start == right.Start ? left.End >= right.End : left.Start >= right.Start;
    
    public static implicit operator FileRange((FilePosition start, FilePosition end) tuple) => new FileRange(tuple.start, tuple.end);

    public static implicit operator FileRange((int startLine, int startCharacter, int endLine, int endCharacter) tuple)
        => new FileRange(tuple.startLine, tuple.startCharacter, tuple.endLine, tuple.endCharacter);
}