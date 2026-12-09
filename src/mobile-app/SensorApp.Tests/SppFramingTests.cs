using System.Text;
using SensorApp.Core.Protocol;
using SensorApp.Core.Services;
using Xunit;

namespace SensorApp.Tests;

public class SppFramingTests
{
    [Fact]
    public void MatchesFirmwareCrcAndGetInfoExample()
    {
        Assert.Equal(0xf4, SppFraming.Crc8(Encoding.ASCII.GetBytes("123456789")));
        Assert.Equal(Convert.FromHexString("A501020207FF"), SppFraming.Encode(FrameType.Command, [2, 7]));
    }

    [Fact]
    public void ReadsFragmentedAndConcatenatedFramesAtEveryBoundary()
    {
        byte[] state = Convert.FromHexString("030003057800FF000C00FFFF63000000");
        byte[] response = [2, 7, 0, 2, 0, 2, 0, 5, 0, 0, 0];
        byte[] stream = [.. SppFraming.Encode(FrameType.State, state), .. SppFraming.Encode(FrameType.Response, response)];
        for (int split = 0; split <= stream.Length; split++)
        {
            var decoder = new SppFrameDecoder();
            var packets = decoder.Feed(stream.AsSpan(0, split)).Concat(decoder.Feed(stream.AsSpan(split))).ToArray();
            Assert.Equal(2, packets.Length);
            Assert.Equal(PacketKind.State, packets[0].Kind);
            Assert.Equal(state, packets[0].Data);
            Assert.Equal(PacketKind.Response, packets[1].Kind);
            Assert.Equal(response, packets[1].Data);
            Assert.Equal(0, decoder.BufferedBytes);
        }
    }

    [Fact]
    public void RecoversFromNoiseBadCrcBadLengthAndUnknownTypes()
    {
        byte[] bad = SppFraming.Encode(FrameType.State, new byte[16]);
        bad[^1] ^= 0x01;
        byte[] stream = [0, 0xff, 0xa5, 0x99,
            .. bad, 0xa5, 3, 21, 0xff,
            .. SppFraming.Encode((FrameType)99, [1, 2, 3]),
            .. SppFraming.Encode(FrameType.Command, [2, 7]),
            .. SppFraming.Encode(FrameType.Response, [2, 7, 0])];
        var decoder = new SppFrameDecoder();
        var packets = new List<SensorPacket>();
        foreach (byte value in stream)
        {
            packets.AddRange(decoder.Feed([value]));
            Assert.InRange(decoder.BufferedBytes, 0, GpsProtocol.MaxPacket + SppFraming.Overhead);
        }
        var packet = Assert.Single(packets);
        Assert.Equal(PacketKind.Response, packet.Kind);
        Assert.Equal(new byte[] { 2, 7, 0 }, packet.Data);
    }

    [Fact]
    public void PreservesSofInsidePayloadAndBoundsBufferedNoise()
    {
        byte[] payload = Enumerable.Repeat((byte)0xa5, 20).ToArray();
        var decoder = new SppFrameDecoder();
        Assert.Equal(payload, Assert.Single(decoder.Feed(SppFraming.Encode(FrameType.Position, payload))).Data);
        Assert.Empty(decoder.Feed(new byte[100000]));
        Assert.Equal(0, decoder.BufferedBytes);
        Assert.Throws<ArgumentOutOfRangeException>(() => SppFraming.Encode(FrameType.Command, new byte[21]));
    }
}
