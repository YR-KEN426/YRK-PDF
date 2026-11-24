using System.Text;

namespace Yrk.Fuzz;

internal static class Mutation
{
    private static readonly byte[][] Interesting = [
        [0], [255], [127], [128], [0, 0, 0, 128], [255, 255, 255, 127],
        "null"u8.ToArray(), "[]"u8.ToArray(), "{}"u8.ToArray(), "../"u8.ToArray(),
        "-1"u8.ToArray(), "2147483647"u8.ToArray(), "1e309"u8.ToArray(),
        "NaN"u8.ToArray(), Encoding.UTF8.GetBytes("ไทย"),
        "/Length 2147483647"u8.ToArray(), "\"Path\":null"u8.ToArray(),
    ];

    public static byte[] Apply(Random random, List<byte[]> corpus)
    {
        var bytes = corpus[random.Next(corpus.Count)].ToList();
        var rounds = random.Next(1, 5);
        for (var round = 0; round < rounds; round++)
        {
            var at = random.Next(bytes.Count + 1);
            var count = Math.Min(random.Next(1, 65), bytes.Count - at);
            switch (random.Next(8))
            {
                case 0: if (at < bytes.Count) bytes[at] ^= (byte)(1 << random.Next(8)); break;
                case 1: if (at < bytes.Count) bytes[at] = (byte)random.Next(256); break;
                case 2:
                    var inserted = new byte[random.Next(1, 65)]; random.NextBytes(inserted); bytes.InsertRange(at, inserted); break;
                case 3: bytes.RemoveRange(at, count); break;
                case 4: bytes.InsertRange(at, bytes.GetRange(at, count)); break;
                case 5:
                    var other = corpus[random.Next(corpus.Count)];
                    bytes.RemoveRange(at, bytes.Count - at);
                    bytes.AddRange(other.Skip(random.Next(other.Length + 1))); break;
                case 6: bytes.RemoveRange(at, bytes.Count - at); break;
                case 7:
                    bytes.RemoveRange(at, count); bytes.InsertRange(at, Interesting[random.Next(Interesting.Length)]); break;
            }
        }
        return bytes.Take(Program.MaxInput).ToArray();
    }
}
