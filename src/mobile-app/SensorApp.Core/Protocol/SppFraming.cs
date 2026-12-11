using System.Runtime.InteropServices;
using SensorApp.Core.Services;

namespace SensorApp.Core.Protocol;

public enum FrameType : byte { Command = 1, Response = 2, State = 3, Position = 4, Satellites = 5 }

public static class SppFraming
{
    public const byte Start = 0xa5;
    public const int Overhead = 4;

    public static byte[] Encode(FrameType type, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > GpsProtocol.MaxPacket) throw new ArgumentOutOfRangeException(nameof(payload));
        byte[] frame = new byte[payload.Length + Overhead];
        frame[0] = Start;
        frame[1] = (byte)type;
        frame[2] = (byte)payload.Length;
        payload.CopyTo(frame.AsSpan(3));
        frame[^1] = Crc8(frame.AsSpan(1, payload.Length + 2));
        return frame;
    }

    public static byte Crc8(ReadOnlySpan<byte> bytes)
    {
        byte crc = 0;
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (byte)((crc & 0x80) != 0 ? (crc << 1) ^ 0x07 : crc << 1);
        }
        return crc;
    }
}

// One decoder per connection/read loop; retains at most one 24-byte frame.
public sealed class SppFrameDecoder
{
    private readonly List<byte> buffer = new(GpsProtocol.MaxPacket + SppFraming.Overhead);
    public int BufferedBytes => buffer.Count;

    public IReadOnlyList<SensorPacket> Feed(ReadOnlySpan<byte> bytes)
    {
        var packets = new List<SensorPacket>();
        foreach (byte value in bytes)
        {
            buffer.Add(value);
            while (buffer.Count > 0)
            {
                int start = buffer.IndexOf(SppFraming.Start);
                if (start < 0) { buffer.Clear(); break; }
                if (start > 0) buffer.RemoveRange(0, start);
                if (buffer.Count < 3) break;
                int length = buffer[2];
                if (length > GpsProtocol.MaxPacket) { buffer.RemoveAt(0); continue; }
                int frameLength = length + SppFraming.Overhead;
                if (buffer.Count < frameLength) break;
                var span = CollectionsMarshal.AsSpan(buffer);
                if (SppFraming.Crc8(span.Slice(1, length + 2)) != span[frameLength - 1])
                {
                    buffer.RemoveAt(0);
                    continue;
                }
                PacketKind? kind = (FrameType)span[1] switch
                {
                    FrameType.Response => PacketKind.Response,
                    FrameType.State => PacketKind.State,
                    FrameType.Position => PacketKind.Position,
                    FrameType.Satellites => PacketKind.Satellites,
                    _ => null
                };
                if (kind is { } known) packets.Add(new(known, span.Slice(3, length).ToArray()));
                buffer.RemoveRange(0, frameLength);
            }
        }
        return packets;
    }
}
