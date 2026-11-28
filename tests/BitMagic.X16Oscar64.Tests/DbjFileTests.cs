using BitMagic.X16Oscar64.Dbj;

namespace BitMagic.X16Oscar64.Tests;

[TestClass]
public sealed class DbjFileTests
{
    [TestMethod]
    public void ReadsAllSections()
    {
        var dbj = DbjFile.Load(Path.Combine(AppContext.BaseDirectory, "programs", "out", "types_o0.dbj"));

        Assert.IsNotEmpty(dbj.Memory);
        Assert.IsNotEmpty(dbj.Variables);
        Assert.IsNotEmpty(dbj.Functions);
        Assert.IsNotEmpty(dbj.Types);

        var main = dbj.Functions.Single(f => f.Name == "main");
        Assert.AreEqual("main()->i16", main.XName);
        Assert.IsNotEmpty(main.Lines);
        Assert.EndsWith("types.c", main.Source);
    }

    [TestMethod]
    public void IgnoresUnknownFieldsAndToleratesMissingOnes()
    {
        var dbj = DbjFile.Parse("""
            {
              "memory": [],
              "future": {"anything": [1, 2, 3]},
              "functions": [ {"name": "f", "start": 10, "end": 20, "extra": true} ],
              "types": [ {"typeid": 0, "size": 2, "type": "int", "newfield": "x"}, ],
            }
            """);

        Assert.IsEmpty(dbj.Variables);
        var f = dbj.Functions.Single();
        Assert.AreEqual(10, f.Start);
        Assert.IsEmpty(f.Lines);
        Assert.AreEqual("int", dbj.Types.Single().Type);
    }

    [TestMethod]
    public void BackslashesInPathsAreSeparators()
    {
        // Oscar64 doesn't escape strings, so a Windows path comes out with bare backslashes
        var dbj = DbjFile.Parse("""{"functions": [ {"name": "f", "source": "C:\Work\new\types.c", "line": 3} ]}""");

        Assert.AreEqual("C:/Work/new/types.c", dbj.Functions.Single().Source);
    }
}
