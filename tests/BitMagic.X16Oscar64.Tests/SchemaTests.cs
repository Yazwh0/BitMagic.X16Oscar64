using System.Text.Json.Nodes;
using BitMagic.X16Oscar64.SchemaGenerator;
using BitMagic.X16Oscar64.Settings;
using Newtonsoft.Json.Linq;

namespace BitMagic.X16Oscar64.Tests;

[TestClass]
public sealed class SchemaTests
{
    private static JsonObject BaseSchema() => new()
    {
        ["$schema"] = "http://json-schema.org/draft-07/schema#",
        ["title"] = "BitMagic debug project",
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["source"] = new JsonObject { ["type"] = "string" },
            ["files"] = new JsonObject { ["type"] = "array" },
            ["sdCardFiles"] = new JsonObject { ["type"] = "array", ["x-category"] = "SD Card" },
            ["memoryFillValue"] = new JsonObject { ["type"] = "integer", ["default"] = 0 },
            ["debugMode"] = new JsonObject
            {
                ["type"] = new JsonArray("object", "null"),
                ["properties"] = new JsonObject
                {
                    ["package"] = new JsonObject { ["type"] = new JsonArray("string", "null") },
                    ["assembly"] = new JsonObject { ["type"] = "string" },
                    ["type"] = new JsonObject { ["type"] = new JsonArray("string", "null") },
                    ["settings"] = new JsonObject { ["type"] = new JsonArray("object", "null") },
                },
            },
        },
    };

    private static JsonObject Settings(JsonObject schema) => (JsonObject)schema["properties"]!["debugMode"]!["properties"]!["settings"]!;

    [TestMethod]
    public void SettingsBitMagicLooksAfterAreKept()
    {
        var properties = (JsonObject)ProjectSchema.Generate(BaseSchema())["properties"]!;

        Assert.IsTrue(properties.ContainsKey("sdCardFiles"));
        Assert.IsTrue(properties.ContainsKey("memoryFillValue"));
        Assert.AreEqual("SD Card", (string?)properties["sdCardFiles"]!["x-category"]);
    }

    [TestMethod]
    public void SettingsOscar64LooksAfterAreDropped()
    {
        var properties = (JsonObject)ProjectSchema.Generate(BaseSchema())["properties"]!;

        Assert.IsFalse(properties.ContainsKey("source"));
        Assert.IsFalse(properties.ContainsKey("files"));

        var debugMode = (JsonObject)properties["debugMode"]!["properties"]!;
        Assert.IsTrue(debugMode.ContainsKey("package"));
        Assert.IsTrue(debugMode.ContainsKey("assembly"));
        Assert.IsFalse(debugMode.ContainsKey("type"));
    }

    /// <summary>The settings need source or programs, so neither is required by itself; each of programs needs its filename.</summary>
    [TestMethod]
    public void DebugModeAndEachProgramsFilenameAreRequired()
    {
        var schema = ProjectSchema.Generate(BaseSchema());

        CollectionAssert.AreEqual(new[] { "debugMode" }, ((JsonArray)schema["required"]!).Select(i => (string?)i).ToArray());
        CollectionAssert.AreEqual(new[] { "settings" }, ((JsonArray)schema["properties"]!["debugMode"]!["required"]!).Select(i => (string?)i).ToArray());
        Assert.AreEqual(0, ((JsonArray)Settings(schema)["required"]!).Count);

        var program = Settings(schema)["properties"]!["programs"]!["items"]!;
        CollectionAssert.AreEqual(new[] { "filename" }, ((JsonArray)program["required"]!).Select(i => (string?)i).ToArray());
        Assert.AreEqual("file", (string?)program["properties"]!["filename"]!["x-editor"]);
        Assert.AreEqual("array", (string?)program["properties"]!["compilerArgs"]!["type"]);
    }

    /// <summary>The settings page shows the Oscar64 settings at the top, in their own categories, Oscar64's first.</summary>
    [TestMethod]
    public void TheSettingsPageShowsOscar64sSettingsFirst()
    {
        var schema = ProjectSchema.Generate(BaseSchema());
        var debugMode = schema["properties"]!["debugMode"]!;

        Assert.IsTrue((bool)debugMode["x-flatten"]!);
        Assert.IsTrue((bool)Settings(schema)["x-flatten"]!);
        Assert.AreEqual(ProjectSchema.DebuggerCategory, (string?)debugMode["properties"]!["package"]!["x-category"]);
        Assert.AreEqual(OscarSettings.BuildCategory, (string?)schema["x-categoryOrder"]![0]);
    }

    [TestMethod]
    public void SettingsHaveTheirHints()
    {
        var properties = (JsonObject)Settings(ProjectSchema.Generate(BaseSchema()))["properties"]!;

        var source = properties["source"]!;
        Assert.AreEqual("file", (string?)source["x-editor"]);
        Assert.AreEqual("c", (string?)source["x-fileFilter"]![0]);
        Assert.AreEqual(OscarSettings.BuildCategory, (string?)source["x-category"]);

        CollectionAssert.AreEqual(new[] { "ready", "terminate" }, ((JsonArray)properties["onProgramEnd"]!["enum"]!).Select(i => (string?)i).ToArray());
        Assert.IsFalse(properties.ContainsKey("terminateAtEnd"));
    }

    /// <summary>The schema's defaults are what the debugger uses when a setting is left out.</summary>
    [TestMethod]
    public void DefaultsAreTheDebuggers()
    {
        var properties = (JsonObject)ProjectSchema.SettingsSchema()["properties"]!;
        var defaults = new JObject();
        foreach (var (name, value) in properties)
        {
            if (value!["default"] is { } d)
                defaults[name] = JToken.Parse(d.ToJsonString());
        }

        var read = defaults.ToObject<OscarSettings>()!;
        var expected = new OscarSettings();
        Assert.AreEqual(expected.Run, read.Run);
        Assert.AreEqual(expected.RenderOnStop, read.RenderOnStop);
        Assert.AreEqual(expected.OnProgramEnd, read.OnProgramEnd);
        Assert.IsTrue((bool)properties["run"]!["default"]!);
        Assert.IsFalse((bool)properties["stopOnEntry"]!["default"]!);
    }

    /// <summary>Settings are read ignoring case, as X16D gives them to the debugger.</summary>
    [TestMethod]
    public void SettingsAreReadByTheirSchemaNames()
    {
        var settings = JObject.Parse("""{ "source": "main.c", "stopOnEntry": true, "onProgramEnd": "terminate", "compilerArgs": ["-dDEBUG", "-i=include"] }""").ToObject<OscarSettings>()!;

        Assert.AreEqual("main.c", settings.Source);
        Assert.IsTrue(settings.StopOnEntry);
        Assert.IsTrue(settings.TerminateAtEnd);
        CollectionAssert.AreEqual(new[] { "-dDEBUG", "-i=include" }, settings.CompilerArgs);
    }

    [TestMethod]
    public void ProgramIsWorkedOutFromTheSource()
    {
        Assert.AreEqual(Path.Combine("build", "main.prg"), new OscarSettings { Source = "main.c" }.ProgramFile());
        Assert.AreEqual(Path.Combine("src", "build", "game.prg"), new OscarSettings { Source = "src/game.c" }.ProgramFile());
        Assert.AreEqual(Path.Combine("out", "game.prg"), new OscarSettings { Source = "src/game.c", OutputFolder = "out" }.ProgramFile());
        Assert.AreEqual("x.prg", new OscarSettings { Source = "main.c", Program = "x.prg" }.ProgramFile());
        Assert.IsNull(new OscarSettings().ProgramFile());
    }

    [TestMethod]
    public void OneProgramIsNamedAfterItsPrg()
    {
        var single = new OscarSettings { Source = "src/menu.c", Dbj = "debug/menu.dbj" }.ProgramList().Single();

        Assert.AreEqual("MENU.PRG", single.Name);
        Assert.AreEqual(Path.Combine("src", "build", "menu.prg"), single.Prg);
        Assert.AreEqual("debug/menu.dbj", single.Dbj);
        Assert.AreEqual(0, new OscarSettings().ProgramList().Count);
    }

    [TestMethod]
    public void SeveralProgramsHaveTheirNamesOnTheSdCard()
    {
        var settings = JObject.Parse("""
            {
                "outputFolder": "out",
                "programs": [
                    { "filename": "src/menu.c" },
                    { "filename": "src/game.c", "outputFilename": "/GAMES/GAME.PRG", "compilerArgs": ["-dLEVELS=3"] },
                    { "filename": "src/tool.c", "program": "prebuilt/tool.prg" }
                ]
            }
            """).ToObject<OscarSettings>()!;

        var list = settings.ProgramList();

        CollectionAssert.AreEqual(new[] { "MENU.PRG", "GAMES/GAME.PRG", "TOOL.PRG" }, list.Select(p => p.Name).ToArray());
        CollectionAssert.AreEqual(new[] { Path.Combine("out", "menu.prg"), Path.Combine("out", "game.prg"), "prebuilt/tool.prg" }, list.Select(p => p.Prg).ToArray());
        CollectionAssert.AreEqual(new[] { "-dLEVELS=3" }, settings.Programs[1].CompilerArgs);
        Assert.IsTrue(list.All(p => p.Dbj is null));
    }

    [TestMethod]
    public void ProgramsWithoutAFilenameAreAnError()
    {
        var settings = new OscarSettings { Programs = [new ProgramSettings { OutputFilename = "GAME.PRG" }] };

        Assert.ThrowsExactly<Exception>(() => settings.ProgramList());
    }

    /// <summary>vscode/oscar64Project.schema.json is what the generator makes now. Needs BitMagic checked out next to this repository.</summary>
    [TestMethod]
    public void SchemaIsUpToDate()
    {
        var repository = ProjectSchema.RepositoryFolder();
        var basePath = ProjectSchema.FindBaseSchema(repository);
        if (basePath == null)
            Assert.Inconclusive("No BitMagic checkout next to this repository.");

        var expected = ProjectSchema.ToText(ProjectSchema.Generate((JsonObject)JsonNode.Parse(File.ReadAllText(basePath))!));
        var actual = File.ReadAllText(ProjectSchema.DefaultOutput(repository)).Replace("\r\n", "\n");

        Assert.AreEqual(expected, actual, "vscode/oscar64Project.schema.json is out of date: run dotnet run --project tools/BitMagic.X16Oscar64.SchemaGenerator");
    }
}
