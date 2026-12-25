using System.Buffers.Binary;
using System.Text;

namespace TNagy.Webwright.Internal;

/// <summary>
/// Writes JPEG images as a Motion JPEG AVI file with a constant frame rate. A time slot without a new image is an
/// empty chunk, which players show as the previous image.
/// </summary>
internal sealed class AviWriter : IDisposable
{
    private const int HeaderLength = 224;
    private const long SizeLimit = 1_900_000_000;

    private readonly FileStream _stream;
    private readonly BinaryWriter _writer;
    private readonly List<(uint Offset, int Length)> _index = new();
    private readonly int _fps;
    private byte[]? _pending;
    private long _pendingSlot;
    private int _width;
    private int _height;
    private int _largest;

    public AviWriter(string path, int framesPerSecond)
    {
        _fps = framesPerSecond;
        _stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        _writer = new BinaryWriter(_stream, Encoding.ASCII);
        _writer.Write(new byte[HeaderLength]);
    }

    /// <summary>Adds the image shown from <paramref name="time"/> on. Of images in the same slot the last one is kept.</summary>
    public void Add(byte[] jpeg, TimeSpan time)
    {
        var slot = Math.Max(0, (long)(time.TotalSeconds * _fps));
        if (_pending is not null && slot > _pendingSlot)
        {
            Flush(slot);
        }

        if (_width == 0)
        {
            (_width, _height) = JpegSize(jpeg);
        }

        _pendingSlot = _pending is null ? slot : Math.Max(slot, _pendingSlot);
        _pending = jpeg;
    }

    /// <summary>Completes the file, showing the last image until <paramref name="end"/>.</summary>
    public void Finish(TimeSpan end)
    {
        if (_pending is not null)
        {
            // The first image also stands for the time before it.
            Flush(Math.Max(_pendingSlot + 1, (long)(end.TotalSeconds * _fps)));
            _pending = null;
        }

        var indexStart = _stream.Position;
        _writer.Write("idx1"u8);
        _writer.Write(_index.Count * 16);
        foreach (var (offset, length) in _index)
        {
            _writer.Write("00dc"u8);
            _writer.Write(length > 0 ? 0x10 : 0); // Key frame.
            _writer.Write(offset);
            _writer.Write(length);
        }

        var fileLength = _stream.Position;
        _stream.Position = 0;
        WriteHeader(fileLength, indexStart);
        _writer.Flush();
    }

    public void Dispose()
    {
        _writer.Dispose();
        _stream.Dispose();
    }

    // Writes the pending image and repeats it up to the slot before `next`.
    private void Flush(long next)
    {
        if (_index.Count == 0)
        {
            WriteChunk(_pending!);
            for (long i = 1; i < next && _stream.Position < SizeLimit; i++)
            {
                WriteChunk([]);
            }

            return;
        }

        if (_stream.Position >= SizeLimit)
        {
            return;
        }

        WriteChunk(_pending!);
        for (var i = _index.Count; i < next && _stream.Position < SizeLimit; i++)
        {
            WriteChunk([]);
        }
    }

    private void WriteChunk(byte[] data)
    {
        // Offsets count from the "movi" tag.
        _index.Add(((uint)(_stream.Position - (HeaderLength - 4)), data.Length));
        _writer.Write("00dc"u8);
        _writer.Write(data.Length);
        _writer.Write(data);
        if (data.Length % 2 != 0)
        {
            _writer.Write((byte)0);
        }

        _largest = Math.Max(_largest, data.Length);
    }

    private void WriteHeader(long fileLength, long indexStart)
    {
        var w = _writer;
        w.Write("RIFF"u8);
        w.Write((uint)(fileLength - 8));
        w.Write("AVI "u8);
        w.Write("LIST"u8);
        w.Write(192);
        w.Write("hdrl"u8);
        w.Write("avih"u8);
        w.Write(56);
        w.Write(1_000_000 / _fps);
        w.Write(_largest * _fps);
        w.Write(0);
        w.Write(0x10); // Has an index.
        w.Write(_index.Count);
        w.Write(0);
        w.Write(1); // One stream.
        w.Write(_largest);
        w.Write(_width);
        w.Write(_height);
        w.Write(new byte[16]);

        w.Write("LIST"u8);
        w.Write(116);
        w.Write("strl"u8);
        w.Write("strh"u8);
        w.Write(56);
        w.Write("vids"u8);
        w.Write("MJPG"u8);
        w.Write(0);
        w.Write(0);
        w.Write(0);
        w.Write(1); // Scale.
        w.Write(_fps); // Rate.
        w.Write(0);
        w.Write(_index.Count);
        w.Write(_largest);
        w.Write(-1);
        w.Write(0);
        w.Write((short)0);
        w.Write((short)0);
        w.Write((short)_width);
        w.Write((short)_height);

        w.Write("strf"u8);
        w.Write(40);
        w.Write(40);
        w.Write(_width);
        w.Write(_height);
        w.Write((short)1);
        w.Write((short)24);
        w.Write("MJPG"u8);
        w.Write(_width * _height * 3);
        w.Write(new byte[16]);

        w.Write("LIST"u8);
        w.Write((uint)(indexStart - (HeaderLength - 4)));
        w.Write("movi"u8);
    }

    internal static (int Width, int Height) JpegSize(byte[] jpeg)
    {
        // Walk the segments to the start-of-frame marker.
        for (var i = 2; i + 9 < jpeg.Length && jpeg[i] == 0xFF;)
        {
            var marker = jpeg[i + 1];
            if (marker is >= 0xC0 and <= 0xC3)
            {
                return (BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(i + 7)), BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(i + 5)));
            }

            i += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(i + 2));
        }

        return (0, 0);
    }
}
