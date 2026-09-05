using System;
using System.IO;
using System.Text;

namespace ZeepCentraal.ZeepkistPerformance;

public static class UnityAssetBundleHeader
{
    private const int MaximumHeaderStringLength = 64;

    public static string ReadUnityVersion(Stream stream)
    {
        if (stream == null)
            throw new ArgumentNullException(nameof(stream));
        if (!stream.CanRead)
            throw new ArgumentException("AssetBundle stream is not readable.", nameof(stream));

        string signature = ReadNullTerminatedAscii(stream);
        if (!string.Equals(signature, "UnityFS", StringComparison.Ordinal))
            throw new InvalidDataException("Occlusion AssetBundle has an invalid UnityFS header.");

        ReadRequiredBytes(stream, 4);
        _ = ReadNullTerminatedAscii(stream);
        string unityVersion = ReadNullTerminatedAscii(stream);
        if (string.IsNullOrWhiteSpace(unityVersion))
            throw new InvalidDataException("Occlusion AssetBundle has no Unity version in its header.");
        return unityVersion;
    }

    public static bool IsExactRuntimeMatch(string bundleUnityVersion, string runtimeUnityVersion)
        => string.Equals(bundleUnityVersion, runtimeUnityVersion, StringComparison.Ordinal);

    private static string ReadNullTerminatedAscii(Stream stream)
    {
        var bytes = new byte[MaximumHeaderStringLength];
        int length = 0;
        while (length < bytes.Length)
        {
            int value = stream.ReadByte();
            if (value < 0)
                throw new InvalidDataException("Occlusion AssetBundle header ended unexpectedly.");
            if (value == 0)
                return Encoding.ASCII.GetString(bytes, 0, length);
            bytes[length++] = (byte)value;
        }
        throw new InvalidDataException("Occlusion AssetBundle header contains an oversized string.");
    }

    private static void ReadRequiredBytes(Stream stream, int count)
    {
        for (int index = 0; index < count; index++)
        {
            if (stream.ReadByte() < 0)
                throw new InvalidDataException("Occlusion AssetBundle header ended unexpectedly.");
        }
    }
}
