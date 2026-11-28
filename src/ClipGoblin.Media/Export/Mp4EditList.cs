using System.Buffers.Binary;
using System.Text;

namespace ClipGoblin.Media.Export;

/// <summary>
/// Shortens the video track of an MP4 file through its edit list. A lossless clip has to keep the
/// video frames up to the next keyframe, but players stop presenting where the edit list ends, so the
/// clip still ends at the out-mark. Only numbers inside the moov box change, so this is quick and
/// cannot damage the media data.
/// </summary>
internal static class Mp4EditList
{
    private const int BoxHeaderSize = 8;

    /// <summary>Edit list entries with this media time are "empty edits": a pause before the media starts.</summary>
    private const long EmptyEditMediaTime = -1;

    /// <summary>
    /// Lets the video track present at most <paramref name="mediaSeconds"/> of its media, counted from its
    /// first frame. Returns false and leaves the file alone if its layout is not the expected one.
    /// </summary>
    public static bool TrimVideo(string path, double mediaSeconds)
    {
        using FileStream file = new(path, FileMode.Open, FileAccess.ReadWrite);
        Box? moovLocation = FindTopLevelBox(file, "moov");
        if (moovLocation is not Box moovBox || moovBox.Size > int.MaxValue)
        {
            return false;
        }

        byte[] moov = new byte[moovBox.Size];
        file.Position = moovBox.Offset;
        file.ReadExactly(moov);

        if (!TrimVideo(moov, mediaSeconds))
        {
            return false;
        }

        file.Position = moovBox.Offset;
        file.Write(moov);
        return true;
    }

    /// <summary>Changes the moov box in place; see <see cref="TrimVideo(string, double)"/>.</summary>
    internal static bool TrimVideo(Span<byte> moov, double mediaSeconds)
    {
        Box? mvhd = FindChild(moov, new Box(0, moov.Length), "mvhd");
        Box? videoTrack = FindVideoTrack(moov);
        if (mvhd is null || videoTrack is null)
        {
            return false;
        }

        uint movieTimescale = ReadTimescale(moov, mvhd.Value);
        Box? editList = FindPath(moov, videoTrack.Value, "edts", "elst");
        if (movieTimescale == 0 || editList is null)
        {
            return false;
        }

        long wantedMediaDuration = (long)Math.Round(mediaSeconds * movieTimescale);
        if (!ShortenLastMediaEdit(moov, editList.Value, wantedMediaDuration, out long trackDuration))
        {
            return false;
        }

        Box tkhd = FindChild(moov, videoTrack.Value, "tkhd")!.Value;
        WriteTrackDuration(moov, tkhd, trackDuration);
        WriteMovieDuration(moov, mvhd.Value, LongestTrackDuration(moov));
        return true;
    }

    /// <summary>
    /// Sets the duration of the edit list's only media entry, after any empty edits. Clips written by
    /// mpv have exactly that shape; anything else is left alone.
    /// </summary>
    private static bool ShortenLastMediaEdit(Span<byte> moov, Box elst, long wantedMediaDuration, out long trackDuration)
    {
        trackDuration = 0;
        Span<byte> box = moov.Slice((int)elst.Offset, (int)elst.Size);
        byte version = box[BoxHeaderSize];
        int entryCount = (int)BinaryPrimitives.ReadUInt32BigEndian(box[(BoxHeaderSize + 4)..]);
        int entrySize = version == 1 ? 20 : 12;
        int firstEntry = BoxHeaderSize + 8;
        if (entryCount == 0 || firstEntry + (entryCount * entrySize) > box.Length)
        {
            return false;
        }

        long emptyEditsDuration = 0;
        for (int index = 0; index < entryCount; index++)
        {
            Span<byte> entry = box.Slice(firstEntry + (index * entrySize), entrySize);
            long segmentDuration = version == 1 ? (long)BinaryPrimitives.ReadUInt64BigEndian(entry) : BinaryPrimitives.ReadUInt32BigEndian(entry);
            long mediaTime = version == 1 ? BinaryPrimitives.ReadInt64BigEndian(entry[8..]) : BinaryPrimitives.ReadInt32BigEndian(entry[4..]);
            bool isLast = index == entryCount - 1;

            if (mediaTime == EmptyEditMediaTime && !isLast)
            {
                emptyEditsDuration += segmentDuration;
                continue;
            }

            if (!isLast || mediaTime == EmptyEditMediaTime)
            {
                // More than one media segment: not a layout mpv writes, so do not guess.
                return false;
            }

            if (wantedMediaDuration <= 0 || wantedMediaDuration >= segmentDuration)
            {
                // Nothing to trim: the clip already ends at or before the out-mark.
                return false;
            }

            if (version == 1)
            {
                BinaryPrimitives.WriteUInt64BigEndian(entry, (ulong)wantedMediaDuration);
            }
            else
            {
                BinaryPrimitives.WriteUInt32BigEndian(entry, (uint)wantedMediaDuration);
            }
        }

        trackDuration = emptyEditsDuration + wantedMediaDuration;
        return true;
    }

    private static Box? FindVideoTrack(ReadOnlySpan<byte> moov)
    {
        foreach (Box track in Children(moov, new Box(0, moov.Length), "trak"))
        {
            Box? handler = FindPath(moov, track, "mdia", "hdlr");

            // hdlr: header, version and flags (4), pre_defined (4), then the handler type.
            if (handler is Box hdlr && hdlr.Size >= BoxHeaderSize + 12
                && moov.Slice((int)hdlr.Offset + BoxHeaderSize + 8, 4).SequenceEqual("vide"u8))
            {
                return track;
            }
        }

        return null;
    }

    /// <summary>mvhd and mdhd share the layout: version, flags, creation and modification time, then the timescale.</summary>
    private static uint ReadTimescale(ReadOnlySpan<byte> moov, Box box)
    {
        int timescaleOffset = TimeFieldsOffset(moov, box);
        return BinaryPrimitives.ReadUInt32BigEndian(moov[timescaleOffset..]);
    }

    private static void WriteMovieDuration(Span<byte> moov, Box mvhd, long duration)
    {
        int durationOffset = TimeFieldsOffset(moov, mvhd) + 4;
        WriteVersionedField(moov, mvhd, durationOffset, duration);
    }

    /// <summary>tkhd: version, flags, creation and modification time, track id, a reserved word, then the duration.</summary>
    private static void WriteTrackDuration(Span<byte> moov, Box tkhd, long duration)
    {
        int durationOffset = TimeFieldsOffset(moov, tkhd) + 8;
        WriteVersionedField(moov, tkhd, durationOffset, duration);
    }

    private static long ReadTrackDuration(ReadOnlySpan<byte> moov, Box tkhd)
    {
        int durationOffset = TimeFieldsOffset(moov, tkhd) + 8;
        return IsVersion1(moov, tkhd)
            ? (long)BinaryPrimitives.ReadUInt64BigEndian(moov[durationOffset..])
            : BinaryPrimitives.ReadUInt32BigEndian(moov[durationOffset..]);
    }

    private static long LongestTrackDuration(ReadOnlySpan<byte> moov)
    {
        long longest = 0;
        foreach (Box track in Children(moov, new Box(0, moov.Length), "trak"))
        {
            if (FindChild(moov, track, "tkhd") is Box tkhd)
            {
                longest = Math.Max(longest, ReadTrackDuration(moov, tkhd));
            }
        }

        return longest;
    }

    /// <summary>Offset of the field after creation and modification time, which are 4 or 8 bytes each by version.</summary>
    private static int TimeFieldsOffset(ReadOnlySpan<byte> moov, Box box)
    {
        int timeFieldSize = IsVersion1(moov, box) ? 8 : 4;
        return (int)box.Offset + BoxHeaderSize + 4 + (2 * timeFieldSize);
    }

    private static bool IsVersion1(ReadOnlySpan<byte> moov, Box box)
    {
        return moov[(int)box.Offset + BoxHeaderSize] == 1;
    }

    private static void WriteVersionedField(Span<byte> moov, Box box, int offset, long value)
    {
        if (IsVersion1(moov, box))
        {
            BinaryPrimitives.WriteUInt64BigEndian(moov[offset..], (ulong)value);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(moov[offset..], (uint)Math.Min(value, uint.MaxValue));
        }
    }

    private static Box? FindPath(ReadOnlySpan<byte> moov, Box parent, params ReadOnlySpan<string> path)
    {
        Box current = parent;
        foreach (string type in path)
        {
            if (FindChild(moov, current, type) is not Box child)
            {
                return null;
            }

            current = child;
        }

        return current;
    }

    private static Box? FindChild(ReadOnlySpan<byte> data, Box parent, string type)
    {
        foreach (Box child in Children(data, parent, type))
        {
            return child;
        }

        return null;
    }

    /// <summary>The direct children of <paramref name="parent"/> with the given type. The moov box itself starts at offset 0.</summary>
    private static List<Box> Children(ReadOnlySpan<byte> data, Box parent, string type)
    {
        byte[] wantedType = Encoding.ASCII.GetBytes(type);
        var children = new List<Box>();
        long position = parent.Offset + BoxHeaderSize;
        long end = parent.Offset + parent.Size;
        while (position + BoxHeaderSize <= end)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(data[(int)position..]);
            if (size < BoxHeaderSize || position + size > end)
            {
                // A 64-bit or malformed size inside moov: stop rather than misread.
                break;
            }

            if (data.Slice((int)position + 4, 4).SequenceEqual(wantedType))
            {
                children.Add(new Box(position, size));
            }

            position += size;
        }

        return children;
    }

    /// <summary>Finds a box at the top level of the file, following 64-bit sizes for large mdat boxes.</summary>
    private static Box? FindTopLevelBox(FileStream file, string type)
    {
        byte[] wantedType = Encoding.ASCII.GetBytes(type);
        Span<byte> header = stackalloc byte[16];
        long position = 0;
        while (position + BoxHeaderSize <= file.Length)
        {
            file.Position = position;
            file.ReadExactly(header[..BoxHeaderSize]);
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            if (size == 1)
            {
                file.ReadExactly(header.Slice(BoxHeaderSize, 8));
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(header[BoxHeaderSize..]);
            }
            else if (size == 0)
            {
                // The box runs to the end of the file.
                size = file.Length - position;
            }

            if (size < BoxHeaderSize)
            {
                return null;
            }

            if (header.Slice(4, 4).SequenceEqual(wantedType))
            {
                return new Box(position, size);
            }

            position += size;
        }

        return null;
    }

    /// <summary>A box's position and total size, header included.</summary>
    private readonly record struct Box(long Offset, long Size);
}
