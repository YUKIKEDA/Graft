using System.Reflection;
using System.Text.Json;
using Graft.Core.Scenario;

namespace Graft.Core.Tests;

public sealed class ScenarioSchemaSyncTests
{
    /// <summary>
    /// The schema action set and the parser action set are the same.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - docs/scenario.schema.json is in the repo
    /// - ScenarioActions exposes one public string constant per action
    ///
    /// Steps:
    /// - Read each $defs action const and each oneOf step ref
    /// - Read ScenarioActions constants
    ///
    /// Expected:
    /// - The three sets are equal
    /// </remarks>
    [Fact]
    public void SchemaActions_MatchScenarioActions()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(RepoFile("docs", "scenario.schema.json")));
        var defs = schema.RootElement.GetProperty("$defs");
        var schemaActions = ActionConstants(defs);
        var oneOfActions = OneOfActions(defs);
        var parserActions = typeof(ScenarioActions)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(Order(parserActions), Order(schemaActions));
        Assert.Equal(Order(parserActions), Order(oneOfActions));
    }

    /// <summary>
    /// Every sample scenario matches the schema's closed property set and parses.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - tests/sample-apps/SampleWpfApp.Tests/Scenarios contains the sample JSON files
    ///
    /// Steps:
    /// - For each file, check each step's required properties and reject unknown properties
    /// - ScenarioJson.ParseFile
    ///
    /// Expected:
    /// - Every file parses
    /// </remarks>
    [Fact]
    public void SampleScenarios_MatchSchemaAndParse()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(RepoFile("docs", "scenario.schema.json")));
        var defs = schema.RootElement.GetProperty("$defs");
        var directory = RepoFile("tests", "sample-apps", "SampleWpfApp.Tests", "Scenarios");
        var files = Directory.GetFiles(directory, "*.scenario.json");
        Assert.NotEmpty(files);

        foreach (var file in files)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var step in document.RootElement.GetProperty("steps").EnumerateArray())
            {
                var action = step.GetProperty("action").GetString();
                Assert.False(string.IsNullOrEmpty(action));
                var definition = defs.GetProperty(action!);
                var allowed = definition
                    .GetProperty("properties")
                    .EnumerateObject()
                    .Select(property => property.Name)
                    .ToHashSet(StringComparer.Ordinal);
                foreach (var required in definition.GetProperty("required").EnumerateArray())
                {
                    Assert.True(
                        step.TryGetProperty(required.GetString()!, out _),
                        $"{Path.GetFileName(file)} step {action} is missing {required.GetString()}."
                    );
                }

                foreach (var property in step.EnumerateObject())
                {
                    Assert.True(allowed.Contains(property.Name), $"{Path.GetFileName(file)} step {action} has unknown property {property.Name}.");
                }
            }

            var parsed = ScenarioJson.ParseFile(file);
            Assert.NotEmpty(parsed.Operations);
        }
    }

    /// <summary>
    /// ScenarioJson allowlists match the root, step, and armMessageBox.result constraints in docs/scenario.schema.json.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - docs/scenario.schema.json is present in the repository
    ///
    /// Steps:
    /// - Compare root property keys, every action's property keys, and armMessageBox.result enum values
    ///
    /// Expected:
    /// - Parser allowlists match the schema exactly
    /// </remarks>
    [Fact]
    public void ParserAllowlists_MatchSchema()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(RepoFile("docs", "scenario.schema.json")));
        var rootProps = schema.RootElement.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Order(rootProps), Order(ScenarioJson.AllowedRootProperties));

        var defs = schema.RootElement.GetProperty("$defs");
        var waitOptionsDef = defs.GetProperty("waitOptions");
        Assert.False(waitOptionsDef.GetProperty("additionalProperties").GetBoolean());
        var waitOptionsProps = waitOptionsDef.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Order(waitOptionsProps), Order(ScenarioJson.AllowedWaitOptionsProperties));
        foreach (var waitOptionProp in waitOptionsDef.GetProperty("properties").EnumerateObject())
        {
            Assert.Equal("integer", waitOptionProp.Value.GetProperty("type").GetString());
            Assert.Equal(1, waitOptionProp.Value.GetProperty("minimum").GetInt32());
            Assert.Equal(int.MaxValue, waitOptionProp.Value.GetProperty("maximum").GetInt32());
        }

        var schemaActions = ActionConstants(defs);
        Assert.Equal(Order(schemaActions), Order(ScenarioJson.AllowedStepProperties.Keys.ToHashSet(StringComparer.Ordinal)));

        var timedOperationActions = typeof(ScenarioOperation)
            .Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(TimedScenarioOperation).IsAssignableFrom(type))
            .Select(type =>
            {
                var actionField = typeof(ScenarioActions)
                    .GetFields(BindingFlags.Public | BindingFlags.Static)
                    .Single(field =>
                        field.IsLiteral
                        && field.FieldType == typeof(string)
                        && string.Equals(field.Name + "Operation", type.Name, StringComparison.Ordinal)
                    );
                return (string)actionField.GetRawConstantValue()!;
            })
            .Append(ScenarioActions.WaitForStable)
            .ToHashSet(StringComparer.Ordinal);
        var schemaTimedActions = new HashSet<string>(StringComparer.Ordinal);

        foreach (var action in schemaActions)
        {
            var propsObj = defs.GetProperty(action).GetProperty("properties");
            var expectedProps = propsObj.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            Assert.Equal(Order(expectedProps), Order(ScenarioJson.AllowedStepProperties[action]));

            if (propsObj.TryGetProperty("timeoutMs", out var timeoutProp))
            {
                schemaTimedActions.Add(action);
                Assert.Equal("integer", timeoutProp.GetProperty("type").GetString());
                Assert.Equal(1, timeoutProp.GetProperty("minimum").GetInt32());
                Assert.Equal(int.MaxValue, timeoutProp.GetProperty("maximum").GetInt32());
            }
        }

        Assert.Equal(Order(timedOperationActions), Order(schemaTimedActions));

        var messageBoxEnum = defs.GetProperty("armMessageBox")
            .GetProperty("properties")
            .GetProperty("result")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Order(messageBoxEnum), Order(ScenarioJson.AllowedMessageBoxResults));

        var expectedEasings = new HashSet<string>(StringComparer.Ordinal)
        {
            Graft.Protocol.MouseEasings.EaseInOut,
            Graft.Protocol.MouseEasings.Linear,
        };
        foreach (var easingAction in new[] { "moveHuman", "clickHuman", "doubleClickHuman", "dragHuman" })
        {
            var easingEnum = defs.GetProperty(easingAction)
                .GetProperty("properties")
                .GetProperty("easing")
                .GetProperty("enum")
                .EnumerateArray()
                .Select(e => e.GetString()!)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Equal(Order(expectedEasings), Order(easingEnum));
        }

        var expectedButtons = Graft.Protocol.MouseButtons.All.ToHashSet(StringComparer.Ordinal);
        foreach (var buttonAction in new[] { "clickHuman", "drag", "dragHuman" })
        {
            var buttonEnum = defs.GetProperty(buttonAction)
                .GetProperty("properties")
                .GetProperty("button")
                .GetProperty("enum")
                .EnumerateArray()
                .Select(e => e.GetString()!)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Equal(Order(expectedButtons), Order(buttonEnum));
        }

        var expectedOrigins = Graft.Protocol.DragPointOrigins.All.ToHashSet(StringComparer.Ordinal);
        foreach (var originAction in new[] { "drag", "dragHuman" })
        {
            var originEnum = defs.GetProperty(originAction)
                .GetProperty("properties")
                .GetProperty("origin")
                .GetProperty("enum")
                .EnumerateArray()
                .Select(e => e.GetString()!)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Equal(Order(expectedOrigins), Order(originEnum));
        }

        var expectedStates = Graft.Protocol.Messages.WindowStates.All.ToHashSet(StringComparer.Ordinal);
        var stateEnum = defs.GetProperty("setWindowState")
            .GetProperty("properties")
            .GetProperty("state")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Order(expectedStates), Order(stateEnum));

        var expectedLayoutModes = new HashSet<string>(StringComparer.Ordinal) { ScreenshotLayoutModes.Strict, ScreenshotLayoutModes.BestEffort };
        var layoutModeEnum = defs.GetProperty("screenshot")
            .GetProperty("properties")
            .GetProperty("layoutMode")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Order(expectedLayoutModes), Order(layoutModeEnum));

        var targetSchemaProps = defs.GetProperty("target")
            .GetProperty("properties")
            .EnumerateObject()
            .Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);
        var selectorProps = typeof(Graft.Core.Selectors.Selector)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() is null)
            .Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..])
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Order(selectorProps), Order(targetSchemaProps));

        var wireTargetProps = defs.GetProperty("wireTarget")
            .GetProperty("properties")
            .EnumerateObject()
            .Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);
        var flatQueryProps = new HashSet<string>(StringComparer.Ordinal) { "automationId", "name", "controlType", "nearAutomationId", "nth" };
        Assert.Equal(Order(flatQueryProps), Order(wireTargetProps));

        foreach (var branch in defs.GetProperty("screenshotAnnotation").GetProperty("oneOf").EnumerateArray())
        {
            var props = branch.GetProperty("properties");
            foreach (var selectorProp in new[] { "target", "from", "to" })
            {
                if (props.TryGetProperty(selectorProp, out var refObj))
                {
                    Assert.Equal("#/$defs/wireTarget", refObj.GetProperty("$ref").GetString());
                }
            }
        }

        var expectedMatchModes = Graft.Protocol.DataGridRowMatchModes.All.ToHashSet(StringComparer.Ordinal);
        var selectRowMatchEnum = defs.GetProperty("selectRow")
            .GetProperty("properties")
            .GetProperty("match")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Order(expectedMatchModes), Order(selectRowMatchEnum));

        var rowWhereProps = defs.GetProperty("rowWhere")
            .GetProperty("properties")
            .EnumerateObject()
            .Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Order(["columnKey", "match", "value"]), Order(rowWhereProps));

        var rowWhereMatchEnum = defs.GetProperty("rowWhere")
            .GetProperty("properties")
            .GetProperty("match")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Order(expectedMatchModes), Order(rowWhereMatchEnum));

        var themeSchemaProps = defs.GetProperty("screenshotTheme")
            .GetProperty("properties")
            .EnumerateObject()
            .Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Order(themeSchemaProps), Order(ScenarioJson.AllowedScreenshotThemeProperties));

        var styleSchemaProps = defs.GetProperty("screenshotAnnotationStyle")
            .GetProperty("properties")
            .EnumerateObject()
            .Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Order(styleSchemaProps), Order(ScenarioJson.AllowedScreenshotAnnotationStyleProperties));

        var calloutStyleEnum = defs.GetProperty("calloutStyle")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Order(calloutStyleEnum), Order(ScenarioJson.AllowedCalloutStyles));
    }

    /// <summary>
    /// Screenshot annotation schema definitions declare wireTarget, pixelRect, unified targeting mutual exclusion,
    /// and highlight borderPlacement and borderOffsetPx properties.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - docs/scenario.schema.json is present in the repository
    ///
    /// Steps:
    /// - Inspect $defs.wireTarget, $defs.pixelRect, and every branch of $defs.screenshotAnnotation
    ///
    /// Expected:
    /// - $defs.wireTarget contains exactly the five flat wire selector properties
    /// - $defs.pixelRect requires x, y, width, and height with valid minimum bounds
    /// - All five screenshotAnnotation branches reference $defs.wireTarget and $defs.pixelRect with 4-way oneOf mutual exclusion
    /// - The highlight branch declares borderPlacement enum (center, inside, outside) and non-negative borderOffsetPx
    /// </remarks>
    [Fact]
    public void ScreenshotAnnotationSchema_DeclaresWireTargetPixelRectAndHighlightBorderProperties()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(RepoFile("docs", "scenario.schema.json")));
        var defs = schema.RootElement.GetProperty("$defs");

        var wireTargetProps = defs.GetProperty("wireTarget")
            .GetProperty("properties")
            .EnumerateObject()
            .Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Order(["automationId", "controlType", "name", "nearAutomationId", "nth"]), Order(wireTargetProps));

        var pixelRect = defs.GetProperty("pixelRect");
        var pixelRectProps = pixelRect.GetProperty("properties");
        Assert.Equal(0, pixelRectProps.GetProperty("x").GetProperty("minimum").GetInt32());
        Assert.Equal(0, pixelRectProps.GetProperty("y").GetProperty("minimum").GetInt32());
        Assert.Equal(1, pixelRectProps.GetProperty("width").GetProperty("minimum").GetInt32());
        Assert.Equal(1, pixelRectProps.GetProperty("height").GetProperty("minimum").GetInt32());

        var branches = defs.GetProperty("screenshotAnnotation")
            .GetProperty("oneOf")
            .EnumerateArray()
            .ToDictionary(b => b.GetProperty("properties").GetProperty("type").GetProperty("const").GetString()!, StringComparer.Ordinal);

        Assert.Equal(Order(["arrow", "badge", "callout", "highlight", "redact"]), Order(branches.Keys.ToHashSet(StringComparer.Ordinal)));

        foreach (var nonArrowType in new[] { "highlight", "callout", "badge", "redact" })
        {
            var branch = branches[nonArrowType];
            var props = branch.GetProperty("properties");
            Assert.Equal("#/$defs/wireTarget", props.GetProperty("target").GetProperty("$ref").GetString());
            Assert.Equal("#/$defs/wireTarget", props.GetProperty("targets").GetProperty("items").GetProperty("$ref").GetString());
            Assert.Equal(1, props.GetProperty("targets").GetProperty("minItems").GetInt32());
            Assert.Equal("#/$defs/pixelRect", props.GetProperty("rect").GetProperty("$ref").GetString());

            var targetOneOf = nonArrowType == "badge" ? branch.GetProperty("allOf")[0].GetProperty("oneOf") : branch.GetProperty("oneOf");
            var oneOfRequired = targetOneOf.EnumerateArray().Select(o => o.GetProperty("required")[0].GetString()!).ToHashSet(StringComparer.Ordinal);
            Assert.Equal(Order(["automationId", "rect", "target", "targets"]), Order(oneOfRequired));
        }

        var badgeAllOf = branches["badge"].GetProperty("allOf").EnumerateArray().ToArray();
        Assert.Equal(2, badgeAllOf.Length);
        var badgeContentOneOf = badgeAllOf[1]
            .GetProperty("oneOf")
            .EnumerateArray()
            .Select(o => o.GetProperty("required")[0].GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Order(["label", "step"]), Order(badgeContentOneOf));

        var highlightProps = branches["highlight"].GetProperty("properties");
        var borderPlacementEnum = highlightProps
            .GetProperty("borderPlacement")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToArray();
        Assert.Equal(["center", "inside", "outside"], borderPlacementEnum);
        Assert.Equal(0, highlightProps.GetProperty("borderOffsetPx").GetProperty("minimum").GetDouble());

        var arrowBranch = branches["arrow"];
        var arrowProps = arrowBranch.GetProperty("properties");
        Assert.Equal("#/$defs/wireTarget", arrowProps.GetProperty("from").GetProperty("$ref").GetString());
        Assert.Equal("#/$defs/wireTarget", arrowProps.GetProperty("fromTargets").GetProperty("items").GetProperty("$ref").GetString());
        Assert.Equal("#/$defs/pixelRect", arrowProps.GetProperty("fromRect").GetProperty("$ref").GetString());
        Assert.Equal("#/$defs/wireTarget", arrowProps.GetProperty("to").GetProperty("$ref").GetString());
        Assert.Equal("#/$defs/wireTarget", arrowProps.GetProperty("toTargets").GetProperty("items").GetProperty("$ref").GetString());
        Assert.Equal("#/$defs/pixelRect", arrowProps.GetProperty("toRect").GetProperty("$ref").GetString());

        var arrowSides = arrowBranch.GetProperty("allOf").EnumerateArray().ToArray();
        Assert.Equal(2, arrowSides.Length);
        var fromOneOf = arrowSides[0]
            .GetProperty("oneOf")
            .EnumerateArray()
            .Select(o => o.GetProperty("required")[0].GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        var toOneOf = arrowSides[1]
            .GetProperty("oneOf")
            .EnumerateArray()
            .Select(o => o.GetProperty("required")[0].GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Order(["from", "fromAutomationId", "fromRect", "fromTargets"]), Order(fromOneOf));
        Assert.Equal(Order(["to", "toAutomationId", "toRect", "toTargets"]), Order(toOneOf));
    }

    /// <summary>
    /// The launch schema enforces symmetric dependentRequired pairing for initial window size and position properties.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - docs/scenario.schema.json is present in the repository
    ///
    /// Steps:
    /// - Read $defs.launch.dependentRequired from docs/scenario.schema.json
    ///
    /// Expected:
    /// - Width and height require each other, and X and Y require each other
    /// </remarks>
    [Fact]
    public void LaunchSchema_DeclaresInitialWindowPairDependencies()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(RepoFile("docs", "scenario.schema.json")));
        var dependentRequired = schema.RootElement.GetProperty("$defs").GetProperty("launch").GetProperty("dependentRequired");

        Assert.Equal(["initialWindowHeight"], dependentRequired.GetProperty("initialWindowWidth").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["initialWindowWidth"], dependentRequired.GetProperty("initialWindowHeight").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["initialWindowY"], dependentRequired.GetProperty("initialWindowX").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["initialWindowX"], dependentRequired.GetProperty("initialWindowY").EnumerateArray().Select(e => e.GetString()));
    }

    /// <summary>
    /// Root and every step definition in docs/scenario.schema.json allow an optional non-whitespace description string.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - docs/scenario.schema.json is present in the repository
    ///
    /// Steps:
    /// - Inspect root.properties.description and every $defs step action's properties.description
    /// - Confirm description is not listed in required
    ///
    /// Expected:
    /// - Every entry defines description as an optional string with minLength 1 and pattern "\S"
    /// </remarks>
    [Fact]
    public void Schema_DeclaresOptionalNonWhitespaceDescriptionOnRootAndEveryStep()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(RepoFile("docs", "scenario.schema.json")));
        AssertOptionalNonWhitespaceDescription(schema.RootElement, "root");

        var defs = schema.RootElement.GetProperty("$defs");
        foreach (var action in ActionConstants(defs))
        {
            AssertOptionalNonWhitespaceDescription(defs.GetProperty(action), action);
        }

        static void AssertOptionalNonWhitespaceDescription(JsonElement obj, string context)
        {
            if (obj.TryGetProperty("required", out var required))
            {
                Assert.DoesNotContain("description", required.EnumerateArray().Select(e => e.GetString()));
            }

            Assert.True(obj.GetProperty("properties").TryGetProperty("description", out var desc), $"{context} is missing 'description'.");
            Assert.Equal("string", desc.GetProperty("type").GetString());
            Assert.Equal(1, desc.GetProperty("minLength").GetInt32());
            Assert.Equal(@"\S", desc.GetProperty("pattern").GetString());
        }
    }

    /// <summary>
    /// ScenarioJson rejects unknown properties on both root and step objects.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON with an unknown root property and a scenario JSON with an unknown step property
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Both throw GraftException with code action.failed mentioning unknown property
    /// </remarks>
    [Theory]
    [InlineData("""{ "v": 1, "extra": true, "steps": [ { "action": "listWindows" } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "invoke", "automationId": "Btn", "typo": 1 } ] }""")]
    public void Parse_UnknownRootOrStepProperty_ThrowsGraftException(string json)
    {
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(Graft.Protocol.GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("unknown property", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// ScenarioJson rejects armMessageBox.result values outside the schema enum.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON armMessageBox step with result "Retry"
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed listing valid enum values
    /// </remarks>
    [Fact]
    public void Parse_ArmMessageBoxInvalidResult_ThrowsGraftException()
    {
        const string json = """{ "v": 1, "steps": [ { "action": "armMessageBox", "result": "Retry" } ] }""";

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(Graft.Protocol.GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("result", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// ScenarioJson rejects overflowing launch.timeoutSeconds values cleanly.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON launch step with timeoutSeconds exceeding double/TimeSpan bounds
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed instead of OverflowException
    /// </remarks>
    [Theory]
    [InlineData("1e309")]
    [InlineData("1e20")]
    [InlineData("1e-10")]
    [InlineData("4294967.295")]
    [InlineData("5000000")]
    public void Parse_LaunchOverflowOrNonFiniteTimeout_ThrowsGraftException(string timeoutLiteral)
    {
        var json = $$"""{ "v": 1, "steps": [ { "action": "launch", "appPath": "App.exe", "timeoutSeconds": {{timeoutLiteral}} } ] }""";

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(Graft.Protocol.GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// Screenshot schema declares crop, canvasPadding, and canvasBackground backed by pixelRect, screenshotCrop, and canvasPadding $defs.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - docs/scenario.schema.json is present in the repository
    ///
    /// Steps:
    /// - Inspect $defs.screenshot.properties and the referenced $defs.pixelRect, $defs.screenshotCrop, and $defs.canvasPadding definitions
    ///
    /// Expected:
    /// - screenshot references #/$defs/screenshotCrop and #/$defs/canvasPadding and defines canvasBackground as a non-whitespace string
    /// - screenshotCrop declares three oneOf branches and canvasPadding declares integer and object oneOf branches
    /// </remarks>
    [Fact]
    public void ScreenshotSchema_DeclaresCropAndCanvasPaddingDefinitions()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(RepoFile("docs", "scenario.schema.json")));
        var defs = schema.RootElement.GetProperty("$defs");
        var screenshotProps = defs.GetProperty("screenshot").GetProperty("properties");

        Assert.Equal("#/$defs/screenshotCrop", screenshotProps.GetProperty("crop").GetProperty("$ref").GetString());
        Assert.Equal("#/$defs/canvasPadding", screenshotProps.GetProperty("canvasPadding").GetProperty("$ref").GetString());
        var bg = screenshotProps.GetProperty("canvasBackground");
        Assert.Equal("string", bg.GetProperty("type").GetString());
        Assert.Equal(@"\S", bg.GetProperty("pattern").GetString());

        var pixelRectProps = defs.GetProperty("pixelRect").GetProperty("properties").EnumerateObject().Select(p => p.Name).ToHashSet();
        Assert.Equal(["height", "width", "x", "y"], Order(pixelRectProps));

        var cropOneOf = defs.GetProperty("screenshotCrop").GetProperty("oneOf");
        Assert.Equal(3, cropOneOf.GetArrayLength());
        Assert.Equal(
            "#/$defs/wireTarget",
            cropOneOf[1].GetProperty("properties").GetProperty("targets").GetProperty("items").GetProperty("$ref").GetString()
        );

        var paddingOneOf = defs.GetProperty("canvasPadding").GetProperty("oneOf");
        Assert.Equal(2, paddingOneOf.GetArrayLength());
    }

    /// <summary>
    /// AppProcessLauncher does not let extraEnvironment overwrite reserved GRAFT_* variables.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - extraEnvironment attempts to override GRAFT_ENABLE, GRAFT_PIPE_NAME, and GRAFT_CONNECT_TOKEN alongside a custom variable
    ///
    /// Steps:
    /// - Call AppProcessLauncher.BuildStartInfo
    ///
    /// Expected:
    /// - Reserved GRAFT_* variables match launcher arguments and custom variable is preserved
    /// </remarks>
    [Fact]
    public void BuildStartInfo_PreservesReservedGraftEnvironmentVariables()
    {
        var extra = new Dictionary<string, string>
        {
            [Graft.Protocol.GraftEnvironmentNames.Enable] = "0",
            [Graft.Protocol.GraftEnvironmentNames.PipeName] = "hijacked",
            [Graft.Protocol.GraftEnvironmentNames.ConnectToken] = "bad",
            ["CUSTOM_FLAG"] = "1",
        };

        var psi = AppProcessLauncher.BuildStartInfo("App.exe", "real-pipe", "real-token", "GraftTest", extra);

        Assert.Equal("1", psi.Environment[Graft.Protocol.GraftEnvironmentNames.Enable]);
        Assert.Equal("real-pipe", psi.Environment[Graft.Protocol.GraftEnvironmentNames.PipeName]);
        Assert.Equal("real-token", psi.Environment[Graft.Protocol.GraftEnvironmentNames.ConnectToken]);
        Assert.Equal("1", psi.Environment["CUSTOM_FLAG"]);
    }

    private static HashSet<string> ActionConstants(JsonElement defs)
    {
        var actions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in defs.EnumerateObject())
        {
            if (
                definition.Value.TryGetProperty("properties", out var properties)
                && properties.TryGetProperty("action", out var action)
                && action.TryGetProperty("const", out var constant)
            )
            {
                actions.Add(constant.GetString()!);
            }
        }

        return actions;
    }

    private static HashSet<string> OneOfActions(JsonElement defs)
    {
        var actions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var branch in defs.GetProperty("step").GetProperty("oneOf").EnumerateArray())
        {
            var reference = branch.GetProperty("$ref").GetString()!;
            actions.Add(reference["#/$defs/".Length..]);
        }

        return actions;
    }

    private static string[] Order(HashSet<string> values) => values.Order(StringComparer.Ordinal).ToArray();

    private static string RepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate) || Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate " + string.Join('/', parts) + " from the test base directory.");
    }
}
