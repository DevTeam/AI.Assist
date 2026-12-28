using System.Text.Json;
using Shouldly;
using Xunit;

namespace AI.Assist.Tests;

/// <summary>Regression of the OrderManagement workflow through the installed tool protocol.</summary>
public sealed class OrderManagementSessionTests
{
    [Fact]
    public void RenameAcrossProjectsAndDetectNewCompilerInputs()
    {
        using var repo = new TempRepo();
        repo.Write("Orders.slnx", """<Solution><Project Path="Domain/Domain.csproj"/><Project Path="App/App.csproj"/></Solution>""");
        repo.Write("Domain/Domain.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        repo.Write("Domain/Contracts.cs", """
            public interface IDiscount { int Compute(); }
            public class Policy : IDiscount { public virtual int Compute() => 1; }
            public partial class Order { }
            """);
        repo.Write("Domain/Order.cs", "public partial class Order { public int Total { get; set; } }");
        repo.Write("App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>
              <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
              <ItemGroup><ProjectReference Include="../Domain/Domain.csproj" /></ItemGroup>
            </Project>
            """);
        repo.Write("App/Program.cs", "System.Console.WriteLine(new Premium().Price());");
        const string source = """
            public class Premium : Policy
            {
                public override int Compute() => 2;
                public int Price() { var policy = new Premium(); return policy.Compute(); }
                private int Unused() => 3;
            }
            """;
        repo.Write("App/Service.cs", source);
        var originalBytes = File.ReadAllBytes(repo.PathOf("App/Service.cs"));
        using var server = McpSession.Start(repo.Root, "--allow-writes");
        server.Request(1, "initialize", new
        {
            protocolVersion = "2025-06-18", capabilities = new { },
            clientInfo = new { name = "order-management", version = "1" }
        });
        server.Notify("notifications/initialized");
        var number = 1;
        JsonElement Call(string name, object arguments)
        {
            var answer = server.Request(++number, "tools/call", new { name, arguments });
            return answer.GetProperty("result").GetProperty("structuredContent");
        }

        var loaded = Call("session_load", new { project = "Orders.slnx" });
        loaded.GetProperty("status").GetString().ShouldBe("ok");
        loaded.GetProperty("projects").GetArrayLength().ShouldBe(2);
        var status = Call("session_status", new { });
        status.GetProperty("projects").GetArrayLength().ShouldBe(2);
        Call("outline", new { file = "App/Program.cs" }).GetRawText().ShouldContain("T:Program");
        Call("get_symbol", new { id = "T:Program" }).GetProperty("file").GetString()!.ShouldContain("Program.cs");
        var flow = Call("data_flow", new { file = "App/Service.cs", startLine = 3, endLine = 3 });
        flow.GetProperty("returns").GetArrayLength().ShouldBe(1, flow.ToString());
        Call("data_flow", new { file = "App/Service.cs", startLine = 3, endLine = 5 })
            .GetProperty("code").GetString().ShouldBe("ambiguous_region");
        var generation = status.GetProperty("generation").GetInt32();
        repo.Write("Domain/Order.cs", "public partial class Order { public long Total { get; set; } }");
        status = Call("session_status", new { });
        status.GetProperty("stale").GetBoolean().ShouldBeFalse();
        status.GetProperty("generation").GetInt32().ShouldBe(generation + 1);
        foreach (var project in status.GetProperty("projects").EnumerateArray())
            project.GetProperty("generation").GetInt32().ShouldBe(generation + 1);
        var order = Call("get_symbol", new { id = "T:Order" });
        order.GetProperty("symbol").GetProperty("declarations").GetArrayLength().ShouldBe(2);
        order.GetProperty("locations").GetArrayLength().ShouldBe(2);
        order.GetProperty("file").GetString().ShouldNotBeNullOrEmpty();
        Call("validate_change", new { planId = "unknown" }).GetProperty("code").GetString().ShouldBe("plan_unknown");
        var unused = Call("find_unused_symbols", new { project = "App" });
        unused.GetRawText().ShouldContain("Unused");
        var overrides = Call("overrides", new { id = "M:Policy.Compute~System.Int32" });
        overrides.GetRawText().ShouldContain("Premium.Compute");
        var preview = Call("rename_preview", new { id = "M:IDiscount.Compute~System.Int32", newName = "Calculate" });
        var plan = new { planId = preview.GetProperty("planId").GetString() };
        preview.GetProperty("files").GetArrayLength().ShouldBe(2, preview.ToString());
        Call("validate_change", plan).GetProperty("valid").GetBoolean().ShouldBeTrue();
        var applied = Call("apply_change", plan);
        applied.GetProperty("applied").GetBoolean().ShouldBeTrue(applied.ToString());
        Call("apply_change", plan).GetProperty("code").GetString().ShouldBe("plan_applied");
        Call("session_status", new { }).GetProperty("stale").GetBoolean().ShouldBeFalse();
        File.ReadAllText(repo.PathOf("App/Service.cs")).ShouldContain("override int Calculate");
        Call("apply_change", new { planId = applied.GetProperty("undoPlanId").GetString() })
            .GetProperty("applied").GetBoolean().ShouldBeTrue();
        File.ReadAllBytes(repo.PathOf("App/Service.cs")).ShouldBe(originalBytes);

        repo.Write("App/Probe.cs", "public class Probe { Missing field; }");
        Call("session_status", new { }).GetProperty("code").GetString().ShouldBe("input_set_changed");
        var refused = Call("diagnostics", new { });
        refused.GetProperty("status").GetString().ShouldBe("refused");
        refused.GetProperty("stale").GetBoolean().ShouldBeTrue();
        Call("session_load", new { });
        var diagnostics = Call("diagnostics", new { severity = "error", includeGenerated = false });
        diagnostics.GetProperty("countsById").GetProperty("CS0246").GetInt32().ShouldBeGreaterThan(0);
        var check = Call("check_code", new { file = "App/Probe.cs", text = "public class Probe {}" });
        check.GetProperty("resolved").GetRawText().ShouldContain("CS0246");
    }
}
