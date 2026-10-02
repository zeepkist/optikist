using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class PatchRegistrationCoverageTests
{
    [Fact]
    public void EveryRegistrationAndLiteralPreflightHasMethodContract()
    {
        var root = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Zeepkist.Performance.Mod.sln"))) root = root.Parent;
        Assert.NotNull(root);
        const string begin = "(?:new\\s+PatchSpec\\s*\\(|\\bPatch\\s*\\(\\s*harmony\\s*,\\s*logger\\s*,\\s*\"[^\"]*\"\\s*,)";
        const string method = "\\s*,\\s*(?:\"(?<method>[^\"]+)\"|nameof\\([^)]*\\.(?<named>\\w+)\\))";
        var pattern = new Regex(begin + "\\s*(?:typeof\\((?<type>[^)]+)\\)|(?<variable>\\w+))" + method);
        var preflight = new Regex("(?:\\bPatchContractRuntime\\.Method|\\bRequire)\\s*\\(\\s*typeof\\((?<type>[^)]+)\\)" + method);
        var variables = new Regex("\\bType\\??\\s+(?<variable>\\w+)\\s*=\\s*typeof\\([^)]+\\)\\.Assembly\\.GetType\\(\\s*\"(?<type>[^\"]+)\"");
        int checkedTargets = 0;
        foreach (string path in Directory.GetFiles(Path.Combine(root!.FullName, "src", "Zeepkist.Performance.Mod"), "*.cs"))
        {
            string source = File.ReadAllText(path);
            var names = variables.Matches(source).Cast<Match>().ToDictionary(match => match.Groups["variable"].Value, match => match.Groups["type"].Value);
            var registrations = pattern.Matches(source).Cast<Match>().ToArray();
            Assert.Equal(new Regex(begin).Matches(source).Count, registrations.Length); // Never silently skip unknown target syntax.
            foreach (Match target in registrations.Concat(preflight.Matches(source).Cast<Match>()))
            {
                string type = target.Groups["type"].Success ? target.Groups["type"].Value : names[target.Groups["variable"].Value];
                string targetMethod = target.Groups["method"].Success ? target.Groups["method"].Value : target.Groups["named"].Value;
                Assert.Contains(PatchContracts.Methods, contract => contract.Name == targetMethod &&
                    (contract.TypeName == type || contract.TypeName.EndsWith("." + type, System.StringComparison.Ordinal)));
                checkedTargets++;
            }
        }
        Assert.True(checkedTargets >= 60, "Registration coverage did not inspect expected targets.");
    }
}
