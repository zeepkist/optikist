using System;
using System.IO;
using System.Security.Cryptography;

namespace ZeepCentraal.ZeepkistPerformance;

internal static class BundleFileIdentity
{
    public static string Describe(string path)
    {
        using (FileStream stream = File.OpenRead(path))
        using (SHA256 hash = SHA256.Create())
        {
            string digest = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            return $"{path}; bytes={stream.Length}; SHA256={digest}";
        }
    }
}
