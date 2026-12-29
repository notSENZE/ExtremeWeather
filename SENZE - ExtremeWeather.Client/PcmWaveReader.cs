using System;
using System.IO;
using System.Text;

namespace SenzeExtremeWeather;

internal static class PcmWaveReader
{
    internal static float[] Read(string path, out int channels, out int sampleRate)
    {
        channels = 0;
        sampleRate = 0;
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream, Encoding.ASCII);
        if (stream.Length < 12 || ReadId(reader) != "RIFF")
        {
            throw new InvalidDataException("Expected a RIFF WAV file.");
        }
        var riffEnd = (long)reader.ReadUInt32() + 8;
        if (riffEnd > stream.Length || riffEnd < 12 || ReadId(reader) != "WAVE")
        {
            throw new InvalidDataException("Invalid or truncated WAV header.");
        }

        ushort format = 0;
        ushort bits = 0;
        ushort blockAlign = 0;
        while (stream.Position + 8 <= riffEnd)
        {
            var id = ReadId(reader);
            var size = reader.ReadUInt32();
            var end = stream.Position + size;
            if (end > riffEnd)
            {
                throw new InvalidDataException("Truncated WAV chunk.");
            }
            if (id == "fmt ")
            {
                if (size < 16)
                {
                    throw new InvalidDataException("Invalid WAV format chunk.");
                }
                format = reader.ReadUInt16();
                channels = reader.ReadUInt16();
                var frequency = reader.ReadUInt32();
                if (frequency == 0 || frequency > int.MaxValue)
                {
                    throw new InvalidDataException("Invalid WAV sample rate.");
                }
                sampleRate = (int)frequency;
                reader.ReadUInt32();
                blockAlign = reader.ReadUInt16();
                bits = reader.ReadUInt16();
            }
            else if (id == "data")
            {
                if (format != 1 || bits != 16 || channels == 0 || sampleRate == 0 || blockAlign != channels * 2)
                {
                    throw new InvalidDataException("Expected 16-bit PCM WAV audio.");
                }
                if (size == 0 || size > int.MaxValue || size % blockAlign != 0)
                {
                    throw new InvalidDataException("Invalid WAV sample data.");
                }
                var pcm = reader.ReadBytes((int)size);
                var samples = new float[pcm.Length / 2];
                for (var index = 0; index < samples.Length; index++)
                {
                    var sample = (short)(pcm[index * 2] | pcm[index * 2 + 1] << 8);
                    samples[index] = sample / 32768f;
                }
                return samples;
            }
            stream.Position = end + (size & 1);
        }
        throw new InvalidDataException("WAV sample data is missing.");
    }

    private static string ReadId(BinaryReader reader)
    {
        return Encoding.ASCII.GetString(reader.ReadBytes(4));
    }
}
