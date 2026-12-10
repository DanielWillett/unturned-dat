using System;
using System.Diagnostics;
using System.IO;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.Data.Project;

internal sealed class SourceDirectoryCache
{
    public File[]? Files; // sorted by path alphabetically
    public int FilesLength;
    public LocalFile[]? LocalFiles;
    public int LocalFilesLength;
    internal int FileCount;
    internal DateTime ReadEffectiveDate;
    internal DateTime NewEffectiveDate;

    public SourceDirectoryCache(File[] files, LocalFile[] localFiles)
    {
        Files = files;
        FilesLength = files.Length;
        LocalFiles = localFiles;
        LocalFilesLength = localFiles.Length;
        FileCount = files.Length;
    }

    public SourceDirectoryCache(int fileCount)
    {
        Files = null!;
        LocalFiles = null!;
        FileCount = fileCount;
    }

    public void Sort(bool useQuickSort)
    {
        if (Files == null || FilesLength <= 1)
            return;

        if (useQuickSort)
            FileSortHelpers.SortFiles(Files.AsSpan(0, FilesLength));
        else
            FileSortHelpers.InsertionSort(Files.AsSpan(0, FilesLength));
    }

    public void TrimIfMajorDifference()
    {
        const double differenceRequiredToTrim = 0.85d;
        if (Files != null)
        {
            double ratio = (double)FilesLength / Files.Length;
            if (ratio <= differenceRequiredToTrim)
            {
                File[] newFiles = new File[FilesLength];
                Array.Copy(Files, 0, newFiles, 0, FilesLength);
                Files = newFiles;
            }
        }
        if (LocalFiles != null)
        {
            double ratio = (double)LocalFilesLength / LocalFiles.Length;
            if (ratio <= differenceRequiredToTrim)
            {
                LocalFile[] newLocalFiles = new LocalFile[LocalFilesLength];
                Array.Copy(LocalFiles, 0, newLocalFiles, 0, LocalFilesLength);
                LocalFiles = newLocalFiles;
            }
        }
    }

    public int FindFile(string path)
    {
        if (Files == null)
            return ~0;

        int low = 0, high = FilesLength - 1;
        while (low <= high)
        {
            int mid = low + (high - low) / 2;
            int cmp = OSPathHelper.PathComparer.Compare(Files[mid].Path, path);
            if (cmp == 0)
                return mid;
            if (cmp < 0)
                low = mid + 1;
            else
                high = mid - 1;
        }

        return ~low;
    }

    public static SourceDirectoryCache Read(BinaryReader reader)
    {
        _ = reader.ReadUInt32();
        int ct = reader.ReadInt32();
        int lclCt = reader.ReadInt32();
        File[] files = new File[ct];
        DateTime readEffectiveDate = DateTime.MinValue;
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
        Span<byte> guidBuffer = stackalloc byte[16];
#else
        byte[] guidBuffer = new byte[16];
#endif
        for (int i = 0; i < ct; ++i)
        {
            ref File file = ref files[i];

            file.Path = reader.ReadString();
            file.EffectiveDate = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
            if (file.EffectiveDate > readEffectiveDate)
                readEffectiveDate = file.EffectiveDate;
            file.Id = reader.ReadUInt16();
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
            int c = reader.Read(guidBuffer);
            if (c < 16) throw new EndOfStreamException();
            file.Guid = new Guid(guidBuffer);
#else
            int c = reader.Read(guidBuffer, 0, 16);
            if (c < 16) throw new EndOfStreamException();
            file.Guid = System.Runtime.InteropServices.MemoryMarshal.Read<Guid>(guidBuffer);
#endif
            file.Type = new QualifiedType(reader.ReadString());
            file.MasterBundleOverride = reader.ReadString();
            if (file.MasterBundleOverride.Length == 0)
                file.MasterBundleOverride = null;
            file.LocalizationFileIndex = reader.ReadInt32();
            file.Flags = reader.ReadUInt16();
#if DEBUG
            _ = file.Category;
#endif
            if ((file.Flags & 16) != 0)
            {
                file.Calibers = new OneOrMore<ushort>(reader.ReadUInt16());
            }
            else if ((file.Flags & 32) != 0)
            {
                byte num = reader.ReadByte();
                ushort[] calibers = new ushort[num];
                for (int n = 0; n < num; ++n)
                    calibers[n] = reader.ReadUInt16();
                file.Calibers = new OneOrMore<ushort>(calibers);
            }
            else
            {
                file.Calibers = OneOrMore<ushort>.Null;
            }
            if ((file.Flags & 64) != 0)
            {
                file.BladeIds = new OneOrMore<byte>(reader.ReadByte());
            }
            else if ((file.Flags & 128) != 0)
            {
                byte num = reader.ReadByte();
                byte[] bladeIds = new byte[num];
                for (int n = 0; n < num; ++n)
                    bladeIds[n] = reader.ReadByte();
                file.BladeIds = new OneOrMore<byte>(bladeIds);
            }
            else
            {
                file.BladeIds = OneOrMore<byte>.Null;
            }
        }

        LocalFile[] lclFiles = new LocalFile[lclCt];
        for (int i = 0; i < lclCt; ++i)
        {
            ref LocalFile file = ref lclFiles[i];

            file.Path = reader.ReadString();
            file.EffectiveDate = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
            if (file.EffectiveDate > readEffectiveDate)
                readEffectiveDate = file.EffectiveDate;
            file.Name = reader.ReadString();
            if (file.Name.Length == 0)
                file.Name = null;
        }

        return new SourceDirectoryCache(files, lclFiles) { ReadEffectiveDate = readEffectiveDate, NewEffectiveDate = DateTime.MinValue };
    }

    public void Write(BinaryWriter writer)
    {
        writer.Write(0u);

        // unnecessary
        // FileSortHelpers.InsertionSort(Files);

        writer.Write(FilesLength);
        writer.Write(LocalFilesLength);
        if (Files != null)
        {
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
            Span<byte> guidBuffer = stackalloc byte[16];
#else
            byte[] guidBuffer = new byte[16];
#endif
            for (int i = 0; i < FilesLength; ++i)
            {
                ref File file = ref Files[i];

                writer.Write(file.Path);
                writer.Write(file.EffectiveDate.Ticks);
                writer.Write(file.Id);
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
                file.Guid.TryWriteBytes(guidBuffer);
#else
                System.Runtime.InteropServices.MemoryMarshal.Write(guidBuffer, ref file.Guid);
#endif
                writer.Write(guidBuffer);
                writer.Write(file.Type.Type);
                writer.Write(file.MasterBundleOverride ?? string.Empty);
                writer.Write(file.LocalizationFileIndex);
                int flags = file.Calibers.Length switch
                {
                    0 => file.Flags & ~(16 | 32),
                    1 => (file.Flags & ~32) | 16,
                    _ => (file.Flags & ~16) | 32
                };
                flags = file.BladeIds.Length switch
                {
                    0 => flags & ~(64 | 128),
                    1 => (flags & ~128) | 64,
                    _ => (flags & ~64) | 128
                };
#if DEBUG
                _ = file.Category;
#endif
                writer.Write((ushort)flags);
                switch (file.Calibers.Length)
                {
                    case 0: break;
                    case 1:
                        writer.Write(file.Calibers.Value);
                        break;
                    default:
                        int ct = Math.Min(byte.MaxValue, (byte)file.Calibers.Length);
                        writer.Write((byte)ct);
                        for (int c = 0; c < ct; ++c)
                            writer.Write(file.Calibers[c]);
                        break;
                }
                switch (file.BladeIds.Length)
                {
                    case 0: break;
                    case 1:
                        writer.Write(file.BladeIds.Value);
                        break;
                    default:
                        int ct = Math.Min(byte.MaxValue, file.BladeIds.Length);
                        writer.Write((byte)ct);
                        for (int c = 0; c < ct; ++c)
                            writer.Write(file.BladeIds[c]);
                        break;
                }
            }
        }

        if (LocalFiles != null)
        {
            for (int i = 0; i < LocalFilesLength; ++i)
            {
                ref LocalFile file = ref LocalFiles[i];

                writer.Write(file.Path);
                writer.Write(file.EffectiveDate.Ticks);
                writer.Write(file.Name ?? string.Empty);
            }
        }
    }

    [DebuggerDisplay("{Path,nq}")]
    public struct File
    {
        public string Path;
        public DateTime EffectiveDate;
        public ushort Id;
        public Guid Guid;
        public QualifiedType Type;
        public string? MasterBundleOverride;

        //  0000 0000 0000 0000
        //                 4321 category
        //               1      has caliber (16)
        //              1       has > 1 caliber (32)
        //             1        has blade ID (64)
        //            1         has > 1blade ID (128)
        //          1           enables shader consolidation (256)
        //         1            disables shader consolidation (512)
        //        1             exclude from master bundle (1024)
        //   432 1              asset bundle version (allows up to 15 versions excl. 0)
        //  1                   bundle path includes file name (32768)
        public ushort Flags;
        public int LocalizationFileIndex;
        public OneOrMore<ushort> Calibers;
        public OneOrMore<byte> BladeIds;

        public readonly AssetCategoryValue Category => new AssetCategoryValue(Flags & 0b1111);
        public readonly int GetBundleFlags()
        {
            int flags;
            if (MasterBundleOverride == null && (Flags & 1024) == 0 /* !excludeFromMB */)
            {
                flags = 2;
            }
            else
            {
                flags = (Flags & 1024) != 0 /* excludeFromMB */ ? 1 : 0;
            }

            if ((Flags & 256) != 0 /* enableShaderConsolidation */ && (Flags & 512) == 0 /* !disableShaderConsolidation */)
            {
                flags |= 8;
            }

            flags |= ((Flags >>> 11) & 0b01111) << 8; // asset bundle version
            return flags;
        }
    }

    [DebuggerDisplay("{Path,nq}")]
    public struct LocalFile
    {
        public string Path;
        public DateTime EffectiveDate;
        public string? Name;
    }
}

file static class FileSortHelpers
{
    public static void SortFiles(Span<SourceDirectoryCache.File> array)
    {
        if (array.Length <= 16)
        {
            InsertionSort(array);
            return;
        }

        int pivotIndex = GetMedianPivotIndex(array);

        Partition(array, pivotIndex, out int lastLower, out int firstGreater, left: 1, right: 2);

        // swap pivot with last element
        (array[firstGreater], array[^2]) = (array[^2], array[firstGreater]);

        Span<SourceDirectoryCache.File> lower = array.Slice(0, lastLower + 1);
        Span<SourceDirectoryCache.File> greater = array.Slice(firstGreater);

        SortFiles(lower);
        SortFiles(greater);
    }

    private static int ComparePaths(Span<SourceDirectoryCache.File> array, int a, int b)
    {
        return OSPathHelper.PathComparer.Compare(array[a].Path, array[b].Path);
    }

    public static void InsertionSort(Span<SourceDirectoryCache.File> array)
    {
        for (int j = 1; j < array.Length; ++j)
        {
            int i = j - 1;
            for (; i >= 0; --i)
            {
                if (ComparePaths(array, j, i) >= 0) break;
            }

            // shift by 1
            SourceDirectoryCache.File key = array[j];
            array.Slice(i + 1, j - i - 1).CopyTo(array.Slice(i + 2));
            array[i + 1] = key;
        }
    }

    private static void Partition(Span<SourceDirectoryCache.File> array, int pivot, out int lastLower, out int firstGreater, int left, int right)
    {
        int j = left - 1, k = array.Length - right;

        while (true)
        {
            while (ComparePaths(array, ++j, pivot) < 0) ;
            while (ComparePaths(array, pivot, --k) < 0) ;
            if (j >= k)
                break;

            (array[j], array[k]) = (array[k], array[j]);
        }

        lastLower = j - 1;
        firstGreater = j;
    }

    private static int GetMedianPivotIndex(Span<SourceDirectoryCache.File> array)
    {
        // array.Length > 16

        // [ A, ..., B, ..., C ]
        //           ^ midIndex
        int midIndex = array.Length / 2;

        // C < A
        if (ComparePaths(array, array.Length - 1, 0) < 0)
        {
            (array[0], array[^1]) = (array[^1], array[0]);
        }
        // B < A
        if (ComparePaths(array, midIndex, 0) < 0)
        {
            (array[0], array[midIndex]) = (array[midIndex], array[0]);
        }
        // C < B
        if (ComparePaths(array, array.Length - 1, midIndex) < 0)
        {
            (array[^1], array[midIndex]) = (array[midIndex], array[^1]);
        }

        (array[^2], array[midIndex]) = (array[midIndex], array[^2]);
        return array.Length - 2;
    }
}