using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ZeepCentraal.Optikist;

public static class LevelIndexPath
{
    public static string GetCentralPath(string levelPath, string indexDirectory)
    {
        if (string.IsNullOrEmpty(indexDirectory))
            throw new ArgumentException("Index directory is required.", nameof(indexDirectory));
        // Extended prefixes are an I/O detail, not part of a level's identity.
        string identity = MetadataCache.NormalizePath(levelPath).ToLowerInvariant();
        using var sha1 = SHA1.Create();
        byte[] hash = sha1.ComputeHash(Encoding.UTF8.GetBytes(identity));
        var key = new StringBuilder(hash.Length * 2);
        foreach (byte value in hash) key.Append(value.ToString("x2"));
        return Path.Combine(indexDirectory, key + ".zeepindex");
    }
}
