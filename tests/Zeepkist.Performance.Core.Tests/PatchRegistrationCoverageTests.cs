using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class PatchRegistrationCoverageTests
{
    [Fact]
    public void EveryLiteralRegistrationAndPreflightHasMethodContract()
    {
        var root = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Zeepkist.Performance.Mod.sln"))) root = root.Parent;
        Assert.NotNull(root);
        var pattern = new Regex("(?:new\\s+PatchSpec\\s*\\(|\\bPatch\\s*\\(\\s*harmony\\s*,\\s*logger\\s*,\\s*\"[^\"]*\"\\s*,|\\bPatchContractRuntime\\.Method\\s*\\()\\s*typeof\\((?<type>[^)]+)\\)\\s*,\\s*(?:\"(?<method>[^\"]+)\"|nameof\\([^)]*\\.(?<named>\\w+)\\))");
        int checkedTargets = 0;
        foreach (string path in Directory.GetFiles(Path.Combine(root!.FullName, "src", "Zeepkist.Performance.Mod"), "*.cs"))
            foreach (Match target in pattern.Matches(File.ReadAllText(path)))
            {
                string type = target.Groups["type"].Value;
                string method = target.Groups["method"].Success ? target.Groups["method"].Value : target.Groups["named"].Value;
                Assert.Contains(PatchContracts.Methods, contract => contract.Name == method &&
                    (contract.TypeName == type || contract.TypeName.EndsWith("." + type, System.StringComparison.Ordinal)));
                checkedTargets++;
            }
        Assert.True(checkedTargets >= 60, "Registration coverage did not inspect expected targets.");
    }
}
