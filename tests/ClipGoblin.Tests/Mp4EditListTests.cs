using System.Buffers.Binary;
using System.Text;
using ClipGoblin.Media.Export;

namespace ClipGoblin.Tests;

public class Mp4EditListTests
{
    private const uint MovieTimescale = 1000;

    [Fact]
    public void Video_edit_is_shortened_and_durations_follow()
    {
        // An empty edit of 6 ms, then 4 s of video, like a clip mpv writes.
        byte[] moov = BuildMoov(version: 0, emptyEdit: 6, mediaEdit: 4000, audioDuration: 3506);

        bool trimmed = Mp4EditList.TrimVideo(moov, mediaSeconds: 3.5);

        Assert.True(trimmed);
        Assert.Equal(3500, ReadLastEditDuration(moov));
        Assert.Equal(3506, ReadTrackDuration(moov, track: 0));
        Assert.Equal(3506, ReadMovieDuration(moov));
    }

    [Fact]
    public void Version_1_boxes_with_64_bit_fields_work_too()
    {
        byte[] moov = BuildMoov(version: 1, emptyEdit: 0, mediaEdit: 4000, audioDuration: 3000);

        Assert.True(Mp4EditList.TrimVideo(moov, mediaSeconds: 3.5));
        Assert.Equal(3500, ReadLastEditDuration(moov));
        Assert.Equal(3500, ReadMovieDuration(moov));
    }

    [Fact]
    public void Never_lengthens_the_video()
    {
        byte[] moov = BuildMoov(version: 0, emptyEdit: 0, mediaEdit: 4000, audioDuration: 4000);
        byte[] original = [.. moov];

        Assert.False(Mp4EditList.TrimVideo(moov, mediaSeconds: 5));
        Assert.Equal(original, moov);
    }

    [Fact]
    public void Trims_a_real_file_in_place()
    {
        string path = Path.Combine(Path.GetTempPath(), $"clipgoblin-elst-{Guid.NewGuid():N}.mp4");
        try
        {
            byte[] mdat = Box("mdat", new byte[100]);
            File.WriteAllBytes(path, [.. Box("ftyp", Encoding.ASCII.GetBytes("isom")), .. mdat, .. BuildMoov(0, 6, 4000, 3506)]);

            Assert.True(Mp4EditList.TrimVideo(path, 3.5));

            byte[] file = File.ReadAllBytes(path);
            byte[] moov = file[(12 + mdat.Length)..];
            Assert.Equal(3500, ReadLastEditDuration(moov));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] BuildMoov(byte version, uint emptyEdit, uint mediaEdit, uint audioDuration)
    {
        byte[] videoTrack = Box("trak", [
            .. TrackHeader(version, emptyEdit + mediaEdit),
            .. Box("edts", EditList(version, emptyEdit, mediaEdit)),
            .. Box("mdia", Handler("vide"))]);
        byte[] audioTrack = Box("trak", [.. TrackHeader(version, audioDuration), .. Box("mdia", Handler("soun"))]);
        return Box("moov", [.. MovieHeader(version, Math.Max(emptyEdit + mediaEdit, audioDuration)), .. videoTrack, .. audioTrack]);
    }

    private static byte[] MovieHeader(byte version, uint duration)
    {
        // Version, flags, creation and modification time, timescale, duration.
        var body = new List<byte> { version, 0, 0, 0 };
        body.AddRange(new byte[version == 1 ? 16 : 8]);
        body.AddRange(BigEndian(MovieTimescale));
        body.AddRange(version == 1 ? BigEndian64(duration) : BigEndian(duration));
        return Box("mvhd", [.. body]);
    }

    private static byte[] TrackHeader(byte version, uint duration)
    {
        // Version, flags, creation and modification time, track id, reserved, duration.
        var body = new List<byte> { version, 0, 0, 0 };
        body.AddRange(new byte[version == 1 ? 16 : 8]);
        body.AddRange(new byte[8]);
        body.AddRange(version == 1 ? BigEndian64(duration) : BigEndian(duration));
        return Box("tkhd", [.. body]);
    }

    private static byte[] EditList(byte version, uint emptyEdit, uint mediaEdit)
    {
        var entries = new List<(uint Duration, int MediaTime)>();
        if (emptyEdit > 0)
        {
            entries.Add((emptyEdit, -1));
        }

        entries.Add((mediaEdit, 0));
        var body = new List<byte> { version, 0, 0, 0 };
        body.AddRange(BigEndian((uint)entries.Count));
        foreach ((uint duration, int mediaTime) in entries)
        {
            body.AddRange(version == 1 ? BigEndian64(duration) : BigEndian(duration));
            body.AddRange(version == 1 ? BigEndian64(mediaTime) : BigEndian((uint)mediaTime));
            body.AddRange(BigEndian(0x00010000));
        }

        return Box("elst", [.. body]);
    }

    private static byte[] Handler(string type)
    {
        return Box("hdlr", [0, 0, 0, 0, 0, 0, 0, 0, .. Encoding.ASCII.GetBytes(type), .. new byte[12]]);
    }

    private static byte[] Box(string type, byte[] body)
    {
        return [.. BigEndian((uint)(body.Length + 8)), .. Encoding.ASCII.GetBytes(type), .. body];
    }

    private static long ReadLastEditDuration(byte[] moov)
    {
        int elst = IndexOf(moov, "elst") - 4;
        byte version = moov[elst + 8];
        int count = (int)BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(elst + 12));
        int entrySize = version == 1 ? 20 : 12;
        int last = elst + 16 + ((count - 1) * entrySize);
        return version == 1 ? (long)BinaryPrimitives.ReadUInt64BigEndian(moov.AsSpan(last)) : BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(last));
    }

    private static long ReadTrackDuration(byte[] moov, int track)
    {
        int tkhd = IndexOf(moov, "tkhd", track) - 4;
        bool isVersion1 = moov[tkhd + 8] == 1;
        int offset = tkhd + 12 + (isVersion1 ? 16 : 8) + 8;
        return isVersion1 ? (long)BinaryPrimitives.ReadUInt64BigEndian(moov.AsSpan(offset)) : BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(offset));
    }

    private static long ReadMovieDuration(byte[] moov)
    {
        int mvhd = IndexOf(moov, "mvhd") - 4;
        bool isVersion1 = moov[mvhd + 8] == 1;
        int offset = mvhd + 12 + (isVersion1 ? 16 : 8) + 4;
        return isVersion1 ? (long)BinaryPrimitives.ReadUInt64BigEndian(moov.AsSpan(offset)) : BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(offset));
    }

    private static int IndexOf(byte[] data, string type, int occurrence = 0)
    {
        byte[] pattern = Encoding.ASCII.GetBytes(type);
        int found = -1;
        for (int index = 0; index <= occurrence; index++)
        {
            found = data.AsSpan(found + 1).IndexOf(pattern) + found + 1;
        }

        return found;
    }

    private static byte[] BigEndian(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] BigEndian64(long value)
    {
        byte[] bytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        return bytes;
    }
}
