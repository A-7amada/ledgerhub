using System.Text.Json;
using Xunit;

namespace LedgerHub.Tests;

/// <summary>LH-135: the v1 event contract (docs/contracts/v1/events.json) is checked against its own samples and against what the processor reads.</summary>
public class ContractTests
{
    private static JsonDocument Load()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "docs", "contracts", "v1", "events.json"))) dir = Path.GetDirectoryName(dir);
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!, "docs", "contracts", "v1", "events.json")));
    }

    private static bool TypeOk(JsonElement v, string t) => t switch
    {
        "string" => v.ValueKind == JsonValueKind.String,
        "number" => v.ValueKind == JsonValueKind.Number,
        "array" => v.ValueKind == JsonValueKind.Array,
        "month" => v.ValueKind == JsonValueKind.String && DateOnly.TryParseExact(v.GetString() + "-01", "yyyy-MM-dd", out _),
        "date" => v.ValueKind == JsonValueKind.String && DateOnly.TryParseExact(v.GetString(), "yyyy-MM-dd", out _),
        _ => false,
    };

    public static List<string> Validate(JsonElement contractEvent, JsonElement payload)
    {
        var errors = new List<string>();
        if (!payload.TryGetProperty("data", out var data)) { errors.Add("data missing"); return errors; }
        foreach (var f in contractEvent.GetProperty("required").EnumerateObject())
        {
            if (!data.TryGetProperty(f.Name, out var v)) errors.Add($"missing {f.Name}");
            else if (!TypeOk(v, f.Value.GetString()!)) errors.Add($"bad type {f.Name}");
        }
        foreach (var f in contractEvent.GetProperty("optional").EnumerateObject())
            if (data.TryGetProperty(f.Name, out var v) && !TypeOk(v, f.Value.GetString()!)) errors.Add($"bad type {f.Name}");
        return errors;
    }

    [Fact]
    public void T0_every_sample_matches_its_contract()
    {
        using var c = Load();
        foreach (var e in c.RootElement.GetProperty("events").EnumerateObject())
            Assert.Empty(Validate(e.Value, e.Value.GetProperty("example")));
    }

    [Fact]
    public void T1_breaking_change_is_detected()
    {
        using var c = Load();
        var emp = c.RootElement.GetProperty("events").GetProperty("employee.upsert");
        JsonDocument Variant(Action<System.Text.Json.Nodes.JsonObject> edit)
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(emp.GetProperty("example").GetRawText())!;
            edit(node["data"]!.AsObject());
            return JsonDocument.Parse(node.ToJsonString());
        }
        using var noSalary = Variant(d => d.Remove("basicSalary"));
        Assert.Contains("missing basicSalary", Validate(emp, noSalary.RootElement));
        using var retyped = Variant(d => d["basicSalary"] = "8000");
        Assert.Contains("bad type basicSalary", Validate(emp, retyped.RootElement));
        using var noCc = Variant(d => d.Remove("costCentreCode"));
        Assert.Empty(Validate(emp, noCc.RootElement));
    }

    [Fact]
    public async Task T2_processor_accepts_every_sample()
    {
        using var c = Load();
        await using var f = new S4Fixture();
        var (t, _, _) = await f.Company("contract");
        var svc = new LedgerHub.Infrastructure.Services.IntegrationService(f.Factory, f.Crypto);
        var handler = svc.ProcessHandler(t);
        foreach (var name in new[] { "costcentre.upsert", "employee.upsert", "employee.terminate", "payroll.posted" })
        {
            var ex = c.RootElement.GetProperty("events").GetProperty(name).GetProperty("example").GetRawText();
            await using var db = f.Factory.Create(t);
            var ev = new LedgerHub.Domain.Integration.WebhookEvent { TenantId = t, EventId = Guid.NewGuid().ToString(), Type = name, Payload = ex, ReceivedUtc = DateTime.UtcNow };
            db.WebhookEvents.Add(ev); await db.SaveChangesAsync();
            await handler(new LedgerHub.Domain.Workflow.Job { Payload = ev.Id.ToString() });
        }
    }
}
