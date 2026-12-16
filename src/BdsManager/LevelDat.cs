using System.Text;

namespace BdsManager;

/// <summary>What level.dat says about a world.</summary>
public sealed record LevelDetails(long? Seed, DateTime? LastPlayed);

/// <summary>Reads Bedrock world folders: which worlds exist, and each world's seed and last-played time (from level.dat).</summary>
public static class LevelDat
{
    /// <summary>Names of the world folders in <paramref name="worldsDirectory"/>, sorted.</summary>
    public static IReadOnlyList<string> ListWorlds(string worldsDirectory)
    {
        if (!Directory.Exists(worldsDirectory)) return [];
        return Directory.GetDirectories(worldsDirectory)
            .Where(d => !Path.GetFileName(d).StartsWith('.')) // BDS Manager's own temporary folders during a restore
            .Where(IsCreated)
            .Select(Path.GetFileName)
            .OfType<string>()
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// True if the server has created the world in this folder (it has level.dat or a db folder). A folder that only
    /// holds the pack lists BDS Manager writes for a new world isn't created yet.
    /// </summary>
    public static bool IsCreated(string worldDirectory) =>
        File.Exists(Path.Combine(worldDirectory, "level.dat")) || Directory.Exists(Path.Combine(worldDirectory, "db"));

    /// <summary>The world's seed, or null if level.dat is missing or can't be read.</summary>
    public static long? TryReadSeed(string worldDirectory) => TryReadDetails(worldDirectory)?.Seed;

    /// <summary>The seed and last-played time from level.dat, or null if it is missing or can't be read.</summary>
    public static LevelDetails? TryReadDetails(string worldDirectory)
    {
        try
        {
            using var stream = File.Open(Path.Combine(worldDirectory, "level.dat"), FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            return ReadDetails(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>
    /// Bedrock level.dat: an 8-byte header (storage version, payload length) followed by a little-endian NBT compound.
    /// The seed is the top-level TAG_Long "RandomSeed".
    /// </summary>
    public static long? ReadSeed(Stream stream) => ReadDetails(stream).Seed;

    /// <summary>Reads the top-level TAG_Longs "RandomSeed" and "LastPlayed" (Unix seconds) from level.dat.</summary>
    public static LevelDetails ReadDetails(Stream stream)
    {
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        reader.ReadInt32(); // storage version
        reader.ReadInt32(); // payload length
        if (reader.ReadByte() != TagCompound) throw new InvalidDataException("level.dat does not start with a compound tag.");
        ReadName(reader);

        long? seed = null;
        DateTime? lastPlayed = null;
        while (true)
        {
            var type = reader.ReadByte();
            if (type == TagEnd) return new LevelDetails(seed, lastPlayed);
            var name = ReadName(reader);
            if (type == TagLong && name == "RandomSeed") seed = reader.ReadInt64();
            else if (type == TagLong && name == "LastPlayed") lastPlayed = FromUnixSeconds(reader.ReadInt64());
            else Skip(reader, type, depth: 0);
            if (seed != null && lastPlayed != null) return new LevelDetails(seed, lastPlayed);
        }
    }

    /// <summary>All top-level numbers (as long), texts (as string) and lists of whole numbers (as int[]) in level.dat. Reads it to the end, so a damaged file throws.</summary>
    public static Dictionary<string, object> ReadValues(Stream stream)
    {
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        reader.ReadInt32(); // storage version
        reader.ReadInt32(); // payload length
        if (reader.ReadByte() != TagCompound) throw new InvalidDataException("level.dat does not start with a compound tag.");
        ReadName(reader);

        var values = new Dictionary<string, object>();
        for (var type = reader.ReadByte(); type != TagEnd; type = reader.ReadByte())
        {
            var name = ReadName(reader);
            switch (type)
            {
                case 1: values[name] = (long)reader.ReadByte(); break;
                case 2: values[name] = (long)reader.ReadInt16(); break;
                case 3: values[name] = (long)reader.ReadInt32(); break;
                case TagLong: values[name] = reader.ReadInt64(); break;
                case 8: values[name] = ReadName(reader); break;
                case 9:
                    var elements = reader.ReadByte();
                    var count = reader.ReadInt32();
                    if (elements == 3 && count is >= 0 and <= 64) values[name] = Enumerable.Range(0, count).Select(_ => reader.ReadInt32()).ToArray();
                    else for (var i = 0; i < count; i++) Skip(reader, elements, depth: 1);
                    break;
                default: Skip(reader, type, depth: 0); break;
            }
        }
        return values;
    }

    /// <summary>
    /// The version of Minecraft that last opened the world, and whether that was a beta or Minecraft Preview: the fifth number
    /// of "lastOpenedWithVersion" is then 1. Null if it isn't noted.
    /// </summary>
    public static (string Version, bool Preview)? OpenedWith(IReadOnlyDictionary<string, object> values) =>
        values.TryGetValue("lastOpenedWithVersion", out var v) && v is int[] { Length: >= 5 } n && n.Any(part => part != 0)
            ? (string.Join('.', n.Take(4)), n[4] != 0)
            : null;

    public static LevelDetails ToDetails(IReadOnlyDictionary<string, object> values) =>
        new(values.TryGetValue("RandomSeed", out var seed) && seed is long s ? s : null,
            values.TryGetValue("LastPlayed", out var played) && played is long p ? FromUnixSeconds(p) : null);

    private static DateTime? FromUnixSeconds(long seconds) =>
        seconds is > 0 and < 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime : null;
    private const byte TagEnd = 0, TagLong = 4, TagCompound = 10;

    private static string ReadName(BinaryReader reader) => Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadUInt16()));

    private static void Skip(BinaryReader reader, byte type, int depth)
    {
        if (depth > 64) throw new InvalidDataException("level.dat is nested too deeply.");
        switch (type)
        {
            case 1: reader.ReadByte(); break;
            case 2: reader.ReadInt16(); break;
            case 3: reader.ReadInt32(); break;
            case 4: reader.ReadInt64(); break;
            case 5: reader.ReadSingle(); break;
            case 6: reader.ReadDouble(); break;
            case 7: SkipBytes(reader, reader.ReadInt32()); break;
            case 8: SkipBytes(reader, reader.ReadUInt16()); break;
            case 9:
                var elementType = reader.ReadByte();
                var count = reader.ReadInt32();
                for (var i = 0; i < count; i++) Skip(reader, elementType, depth + 1);
                break;
            case 10:
                for (var t = reader.ReadByte(); t != TagEnd; t = reader.ReadByte())
                {
                    ReadName(reader);
                    Skip(reader, t, depth + 1);
                }
                break;
            case 11: SkipBytes(reader, checked(reader.ReadInt32() * 4L)); break;
            case 12: SkipBytes(reader, checked(reader.ReadInt32() * 8L)); break;
            default: throw new InvalidDataException($"Unknown tag type {type} in level.dat.");
        }
    }

    private static void SkipBytes(BinaryReader reader, long count)
    {
        if (count < 0) throw new InvalidDataException("Negative length in level.dat.");
        if (reader.BaseStream.Position + count > reader.BaseStream.Length) throw new EndOfStreamException();
        reader.BaseStream.Seek(count, SeekOrigin.Current);
    }
}
