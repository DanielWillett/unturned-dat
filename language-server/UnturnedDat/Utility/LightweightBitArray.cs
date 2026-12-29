using System;
using System.Collections;

namespace UnturnedDat.Data.Utility;

/// <summary>
/// Compact boolean array. Doesn't allocate anything for low array sizes (lte 64).
/// </summary>
#if LSP_INTERNAL
[Microsoft.CodeAnalysis.Embedded]
#endif
internal struct LightweightBitArray
{
    /// <summary>
    /// Arrays larger than this size will allocate a <see cref="BitArray"/>.
    /// </summary>
    public const int MinimumSize = 64;

    private static readonly ulong[] Masks =
    [
        0b0000000000000000000000000000000000000000000000000000000000000000ul,
        0b0000000000000000000000000000000000000000000000000000000000000001ul,
        0b0000000000000000000000000000000000000000000000000000000000000011ul,
        0b0000000000000000000000000000000000000000000000000000000000000111ul,
        0b0000000000000000000000000000000000000000000000000000000000001111ul,
        0b0000000000000000000000000000000000000000000000000000000000011111ul,
        0b0000000000000000000000000000000000000000000000000000000000111111ul,
        0b0000000000000000000000000000000000000000000000000000000001111111ul,
        0b0000000000000000000000000000000000000000000000000000000011111111ul,
        0b0000000000000000000000000000000000000000000000000000000111111111ul,
        0b0000000000000000000000000000000000000000000000000000001111111111ul,
        0b0000000000000000000000000000000000000000000000000000011111111111ul,
        0b0000000000000000000000000000000000000000000000000000111111111111ul,
        0b0000000000000000000000000000000000000000000000000001111111111111ul,
        0b0000000000000000000000000000000000000000000000000011111111111111ul,
        0b0000000000000000000000000000000000000000000000000111111111111111ul,
        0b0000000000000000000000000000000000000000000000001111111111111111ul,
        0b0000000000000000000000000000000000000000000000011111111111111111ul,
        0b0000000000000000000000000000000000000000000000111111111111111111ul,
        0b0000000000000000000000000000000000000000000001111111111111111111ul,
        0b0000000000000000000000000000000000000000000011111111111111111111ul,
        0b0000000000000000000000000000000000000000000111111111111111111111ul,
        0b0000000000000000000000000000000000000000001111111111111111111111ul,
        0b0000000000000000000000000000000000000000011111111111111111111111ul,
        0b0000000000000000000000000000000000000000111111111111111111111111ul,
        0b0000000000000000000000000000000000000001111111111111111111111111ul,
        0b0000000000000000000000000000000000000011111111111111111111111111ul,
        0b0000000000000000000000000000000000000111111111111111111111111111ul,
        0b0000000000000000000000000000000000001111111111111111111111111111ul,
        0b0000000000000000000000000000000000011111111111111111111111111111ul,
        0b0000000000000000000000000000000000111111111111111111111111111111ul,
        0b0000000000000000000000000000000001111111111111111111111111111111ul,
        0b0000000000000000000000000000000011111111111111111111111111111111ul,
        0b0000000000000000000000000000000111111111111111111111111111111111ul,
        0b0000000000000000000000000000001111111111111111111111111111111111ul,
        0b0000000000000000000000000000011111111111111111111111111111111111ul,
        0b0000000000000000000000000000111111111111111111111111111111111111ul,
        0b0000000000000000000000000001111111111111111111111111111111111111ul,
        0b0000000000000000000000000011111111111111111111111111111111111111ul,
        0b0000000000000000000000000111111111111111111111111111111111111111ul,
        0b0000000000000000000000001111111111111111111111111111111111111111ul,
        0b0000000000000000000000011111111111111111111111111111111111111111ul,
        0b0000000000000000000000111111111111111111111111111111111111111111ul,
        0b0000000000000000000001111111111111111111111111111111111111111111ul,
        0b0000000000000000000011111111111111111111111111111111111111111111ul,
        0b0000000000000000000111111111111111111111111111111111111111111111ul,
        0b0000000000000000001111111111111111111111111111111111111111111111ul,
        0b0000000000000000011111111111111111111111111111111111111111111111ul,
        0b0000000000000000111111111111111111111111111111111111111111111111ul,
        0b0000000000000001111111111111111111111111111111111111111111111111ul,
        0b0000000000000011111111111111111111111111111111111111111111111111ul,
        0b0000000000000111111111111111111111111111111111111111111111111111ul,
        0b0000000000001111111111111111111111111111111111111111111111111111ul,
        0b0000000000011111111111111111111111111111111111111111111111111111ul,
        0b0000000000111111111111111111111111111111111111111111111111111111ul,
        0b0000000001111111111111111111111111111111111111111111111111111111ul,
        0b0000000011111111111111111111111111111111111111111111111111111111ul,
        0b0000000111111111111111111111111111111111111111111111111111111111ul,
        0b0000001111111111111111111111111111111111111111111111111111111111ul,
        0b0000011111111111111111111111111111111111111111111111111111111111ul,
        0b0000111111111111111111111111111111111111111111111111111111111111ul,
        0b0001111111111111111111111111111111111111111111111111111111111111ul,
        0b0011111111111111111111111111111111111111111111111111111111111111ul,
        0b0111111111111111111111111111111111111111111111111111111111111111ul,
        0b1111111111111111111111111111111111111111111111111111111111111111ul
    ];

    /// <summary>
    /// Bit array, if allocated.
    /// </summary>
    public BitArray? Bits;

    /// <summary>
    /// If no bit array was allocated, up to 64 bits of the array.
    /// </summary>
    public long BitValue;

    public int Capacity => Bits?.Length ?? MinimumSize;

    public LightweightBitArray(int ct, bool defaultValue = false)
    {
        if (ct > MinimumSize)
        {
            Bits = new BitArray(ct);
        }

        if (defaultValue)
            SetAll(true);
    }

    public bool this[int index]
    {
        get
        {
            if (Bits != null)
                return Bits[index];

            return ((BitValue >>> index) & 1) == 1;
        }
        set
        {
            if (Bits != null)
            {
                Bits[index] = value;
                return;
            }

            long mask = (long)(1ul << index);
            if (value)
                BitValue |= mask;
            else
                BitValue &= ~mask;
        }
    }

    public void SetAll(bool value)
    {
        if (Bits == null)
        {
            BitValue = -1L;
        }
        else
        {
            Bits?.SetAll(value);
        }
    }

    public bool AllEqual(bool value, int count)
    {
        if (Bits != null)
        {
#if NET8_0_OR_GREATER
            return Bits.Count == 0 || (value ? Bits.HasAllSet() : !Bits.HasAnySet());
#else
            if (Bits.Count == 0)
                return true;

            foreach (bool v in Bits)
            {
                if (v != value)
                    return false;
            }

            return true;
#endif
        }

        count = Math.Min(count, MinimumSize);
        long mask = unchecked ( (long)Masks[count] );
        return (BitValue & mask) == (value ? mask : 0);
    }
}

/// <summary>
/// Compact boolean stack. Doesn't allocate anything for low stack sizes (lte 64).
/// </summary>
#if LSP_INTERNAL
[Microsoft.CodeAnalysis.Embedded]
#endif
internal struct LightweightBitStack
{
    /// <summary>
    /// Stacks larger than this size will allocate a <see cref="BitArray"/>.
    /// </summary>
    public const int MinimumSize = 64;

    /// <summary>
    /// Bit array, if allocated.
    /// </summary>
    public BitArray? Bits;

    /// <summary>
    /// If no bit array was allocated, up to 64 bits of the stack.
    /// </summary>
    public long BitValue;

    /// <summary>
    /// Number of bits in the stack.
    /// </summary>
    public int Count;
    
    public bool this[int index]
    {
        get
        {
            if (Bits != null)
                return Bits[index];

            return ((BitValue >>> index) & 1) == 1;
        }
        set
        {
            if (Bits != null)
            {
                Bits[index] = value;
                return;
            }

            long mask = (long)(1ul << index);
            if (value)
                BitValue |= mask;
            else
                BitValue &= ~mask;
        }
    }

    public void Push(bool value)
    {
        if (Count >= MinimumSize || Bits != null)
        {
            if (Bits == null)
            {
                Bits = new BitArray(Count + MinimumSize);
                for (int i = 0; i < MinimumSize; ++i)
                {
                    Bits[i] = ((BitValue >>> i) & 1) == 1;
                }
            }
            else if (Bits.Length <= Count)
            {
                BitArray newArray = new BitArray(Count + MinimumSize);
                for (int i = 0; i < Count; ++i)
                    newArray[i] = Bits[i];

                // this would be ideal but can't be done on arrays of different lengths
                // newArray.Or(Bits);
                Bits = newArray;
            }

            Bits[Count] = value;
        }
        else
        {
            long mask = (long)(1ul << Count);
            if (value)
                BitValue |= mask;
            else
                BitValue &= ~mask;
        }

        ++Count;
    }

    public bool Pop()
    {
        --Count;
        if (Bits == null)
        {
            return ((BitValue >>> Count) & 1) == 1;
        }

        return Bits[Count];
    }
}
