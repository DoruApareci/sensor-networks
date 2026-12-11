using System.Buffers.Binary;

namespace SensorApp.Core.Protocol;

public sealed record SatelliteObservation(byte Id, byte? ElevationDegrees, ushort? AzimuthDegrees,
    byte? SignalDbHz, bool? UsedInFix)
{
    public bool HasDirection => ElevationDegrees.HasValue && AzimuthDegrees.HasValue;
}

public sealed record SatelliteSnapshot(IReadOnlyList<SatelliteObservation> Satellites, byte VisibleCount,
    bool IsValid, bool UsedIdsKnown, bool IsTruncated, DateTimeOffset ReceivedAt);

public sealed class SatelliteSnapshotAssembler
{
    private readonly List<SatelliteObservation> satellites = [];
    private byte? snapshotId;
    private byte nextPart, parts, visible, flags;
    private DateTimeOffset startedAt;

    public void Reset() { snapshotId = null; satellites.Clear(); }

    public SatelliteSnapshot? Accept(ReadOnlySpan<byte> packet, DateTimeOffset now)
    {
        if (packet.Length is < 5 or > 20 || (packet.Length - 5) % 5 != 0)
            throw new InvalidDataException("Pachet sateliți invalid.");
        byte id = packet[0], part = packet[1], partCount = packet[2];
        int entries = (packet.Length - 5) / 5;
        if (partCount is < 1 or > 6 || part >= partCount || (part < partCount - 1 && entries != 3))
            throw new InvalidDataException("Secvență sateliți invalidă.");
        if ((packet[4] & 4) == 0 && (partCount != 1 || packet[3] != 0 || entries != 0))
            throw new InvalidDataException("Stare sateliți invalidă.");
        if (part == 0)
        {
            Reset();
            snapshotId = id;
            nextPart = 0;
            parts = partCount;
            visible = packet[3];
            flags = packet[4];
            startedAt = now;
        }
        if (snapshotId != id || now - startedAt > TimeSpan.FromSeconds(2) || part != nextPart)
        {
            Reset();
            return null;
        }
        if (parts != partCount || visible != packet[3] || flags != packet[4])
            throw new InvalidDataException("Metadate sateliți inconsistente.");
        for (int i = 5; i < packet.Length; i += 5)
        {
            byte prn = packet[i], elevation = packet[i + 1], signal = (byte)(packet[i + 4] & 0x7f);
            ushort azimuth = BinaryPrimitives.ReadUInt16LittleEndian(packet[(i + 2)..]);
            if (prn == 0 || (elevation > 90 && elevation != 255) ||
                (azimuth > 359 && azimuth != ushort.MaxValue) || (signal > 99 && signal != 127) ||
                satellites.Any(s => s.Id == prn) || satellites.Count == 16)
                throw new InvalidDataException("Date satelit invalide.");
            satellites.Add(new(prn, elevation == 255 ? null : elevation,
                azimuth == ushort.MaxValue ? null : azimuth, signal == 127 ? null : signal,
                (flags & 1) != 0 ? (packet[i + 4] & 0x80) != 0 : null));
        }
        nextPart++;
        if (nextPart != parts) return null;
        if (satellites.Count > visible) throw new InvalidDataException("Număr sateliți invalid.");
        var result = new SatelliteSnapshot(satellites.ToArray(), visible, (flags & 4) != 0,
            (flags & 1) != 0, (flags & 2) != 0, now);
        Reset();
        return result;
    }
}
