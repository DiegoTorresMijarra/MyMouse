using System.Globalization;
using System.Text.Json.Nodes;

namespace AiVerse;

/// <summary>Lo que se le manda a la página (Monitor, Totales, Historial y Perfil) y el texto de la tarjeta.</summary>
public static class Views
{
    private const int ActivityWeeks = 18;

    public static string Card(int sessions, int working, int waiting, bool spanish)
    {
        if (sessions == 0) return spanish ? "AiVerse · sin sesiones" : "AiVerse · no sessions";
        return spanish
            ? $"{working} trabajando · {waiting} te {(waiting == 1 ? "espera" : "esperan")}"
            : $"{working} working · {waiting} waiting for you";
    }

    public static string Name(Session s) => s.Name ?? (s.Cwd is null ? s.Id[..Math.Min(8, s.Id.Length)] : Usage.ProjectName(s.Cwd));

    public static JsonObject Monitor(Sessions sessions, Usage usage, StatusLines? lines = null)
    {
        lines ??= StatusLines.Empty;
        var spent = usage.Buckets.GroupBy(p => p.Key.Session).ToDictionary(g => g.Key, g => g.Aggregate(default(Tokens), (t, p) => t + p.Value));
        var list = sessions.All
            .OrderByDescending(s => s.State).ThenBy(s => Name(s), StringComparer.OrdinalIgnoreCase)
            .Select(s =>
            {
                var context = usage.Context(s.Id);
                var info = usage.Info(s.Id);
                return (JsonNode)new JsonObject
                {
                    ["id"] = s.Id,
                    ["agent"] = s.Agent,
                    ["name"] = Name(s),
                    ["project"] = s.Cwd is null ? null : Usage.ProjectName(s.Cwd),
                    ["state"] = s.State.ToString().ToLowerInvariant(),
                    ["detail"] = s.Detail,
                    ["since"] = s.Since.ToUnixTimeMilliseconds(),
                    ["model"] = context?.Model,
                    ["context"] = context?.Context,
                    ["contextPercent"] = lines.Context.TryGetValue(s.Id, out var percent) ? Math.Round(percent)
                        : usage.ContextPercent(s.Id) is { } codex ? Math.Round(codex) : null,
                    ["tokens"] = spent.GetValueOrDefault(s.Id).ToJson(),
                    ["first"] = info?.First.ToUnixTimeMilliseconds(),
                    ["branch"] = info?.Branch,
                    ["herdr"] = s.InHerdr,
                    ["subagents"] = new JsonArray([.. s.Subagents.Select(p => (JsonNode)new JsonObject
                    {
                        ["type"] = p.Value.Type,
                        ["done"] = p.Value.Done,
                        ["context"] = usage.SubagentContext(s.Id, p.Key),
                    })]),
                    ["activity"] = new JsonArray([.. s.Activity.AsEnumerable().Reverse().Select(a => (JsonNode)new JsonObject
                    {
                        ["at"] = a.At.ToUnixTimeMilliseconds(),
                        ["tool"] = a.Tool,
                        ["what"] = a.What,
                        ["agent"] = a.Agent,
                    })]),
                };
            });
        return new JsonObject
        {
            ["sessions"] = new JsonArray([.. list]),
            ["working"] = sessions.Count(SessionState.Working),
            ["waiting"] = sessions.Count(SessionState.Waiting),
            ["quota"] = Quota(lines),
            ["codexQuota"] = CodexQuota(usage),
        };
    }

    /// <summary>La última cuota que dio Codex: cada ventana con su duración en minutos, o <c>null</c>.</summary>
    public static JsonObject? CodexQuota(Usage usage)
    {
        static JsonObject? Window(CodexWindow? w) => w is null ? null : new JsonObject
        {
            ["used"] = Math.Round(w.Used),
            ["minutes"] = w.Minutes,
            ["resetsAt"] = w.ResetsAt?.ToUnixTimeMilliseconds(),
        };
        return usage.CodexQuota is not { } q ? null : new JsonObject
        {
            ["primary"] = Window(q.Primary),
            ["secondary"] = Window(q.Secondary),
            ["at"] = q.At.ToUnixTimeMilliseconds(),
        };
    }

    /// <summary>La cuota del plan, en % y con la hora de renovación (ms Unix), o <c>null</c> si la línea de estado no la ha dado.</summary>
    public static JsonObject? Quota(StatusLines lines)
    {
        static JsonObject? Window(QuotaWindow? w) => w is null
            ? null
            : new JsonObject { ["used"] = Math.Round(w.Used), ["resetsAt"] = w.ResetsAt?.ToUnixTimeMilliseconds() };
        return lines.QuotaAt is not { } at
            ? null
            : new JsonObject { ["fiveHour"] = Window(lines.FiveHour), ["sevenDay"] = Window(lines.SevenDay), ["at"] = at.ToUnixTimeMilliseconds() };
    }

    public static JsonObject Consumption(Usage usage, DateOnly today)
    {
        var all = usage.Buckets.ToList();
        static Tokens Sum(IEnumerable<KeyValuePair<UsageKey, Tokens>> items) => items.Aggregate(default(Tokens), (t, p) => t + p.Value);
        static JsonArray By(List<KeyValuePair<UsageKey, Tokens>> items, Func<UsageKey, string> name) => new([.. items
            .GroupBy(p => name(p.Key))
            .Select(g => (Name: g.Key, Total: Sum(g).Total))
            .OrderByDescending(g => g.Total).Take(10)
            .Select(g => (JsonNode)new JsonObject { ["name"] = g.Name, ["total"] = g.Total })]);
        static string Date(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var byDay = all.GroupBy(p => p.Key.Day).ToDictionary(g => g.Key, Sum);
        var days = byDay.Keys.Order().ToList();
        var streak = 0;
        var best = 0;
        for (var i = 0; i < days.Count; i++)
        {
            streak = i > 0 && days[i - 1].AddDays(1) == days[i] ? streak + 1 : 1;
            best = Math.Max(best, streak);
        }
        var history = all.GroupBy(p => p.Key.Session)
            .Select(g =>
            {
                var start = g.OrderBy(p => p.Key.Day).ThenBy(p => p.Key.Hour).First().Key;
                return (start.Day, start.Hour, Info: usage.Info(g.Key), Session: g.Key, start.Project,
                    Models: g.GroupBy(p => p.Key.Model).OrderByDescending(m => Sum(m).Total).Select(m => m.Key).ToList(), Total: Sum(g).Total);
            })
            .OrderByDescending(s => s.Day).ThenByDescending(s => s.Hour).ThenByDescending(s => s.Info?.First)
            .Take(100)
            .Select(s => (JsonNode)new JsonObject
            {
                ["id"] = s.Session,
                ["day"] = Date(s.Day),
                ["first"] = s.Info?.First.ToUnixTimeMilliseconds(),
                ["active"] = (long?)s.Info?.Active.TotalSeconds,
                ["agent"] = usage.IsCodex(s.Session) ? "codex" : "claude",
                ["project"] = s.Project,
                ["models"] = new JsonArray([.. s.Models.Select(m => (JsonNode)m)]),
                ["total"] = s.Total,
            });

        // Un periodo de Totales: sus tokens, sus sesiones y el reparto por modelo y por proyecto.
        JsonObject Period(DateOnly? from)
        {
            var items = from is { } first ? all.Where(p => p.Key.Day >= first).ToList() : all;
            var view = Sum(items).ToJson();
            view["sessions"] = items.Select(p => p.Key.Session).Distinct().Count();
            view["projectCount"] = items.Select(p => p.Key.Project).Distinct().Count();
            view["models"] = By(items, k => k.Model);
            view["projects"] = By(items, k => k.Project);
            return view;
        }

        // La actividad del Perfil: semanas enteras, de lunes a domingo, hasta hoy.
        var monday = today.AddDays(-((int)today.DayOfWeek + 6) % 7 - 7 * (ActivityWeeks - 1));

        return new JsonObject
        {
            ["totals"] = new JsonObject
            {
                ["today"] = Period(today),
                ["week"] = Period(today.AddDays(-6)),
                ["month"] = Period(today.AddDays(-29)),
                ["all"] = Period(null),
                ["days"] = new JsonArray([.. Enumerable.Range(0, 30).Select(i => today.AddDays(i - 29))
                    .Select(d => (JsonNode)new JsonObject { ["day"] = Date(d), ["total"] = byDay.GetValueOrDefault(d).Total })]),
            },
            ["history"] = new JsonArray([.. history]),
            ["profile"] = new JsonObject
            {
                ["activity"] = new JsonObject
                {
                    ["from"] = Date(monday),
                    ["days"] = new JsonArray([.. Enumerable.Range(0, today.DayNumber - monday.DayNumber + 1)
                        .Select(i => (JsonNode)byDay.GetValueOrDefault(monday.AddDays(i)).Total)]),
                },
                ["sessions"] = all.Select(p => p.Key.Session).Distinct().Count(),
                ["activeDays"] = days.Count,
                ["bestStreak"] = best,
                ["since"] = days.Count == 0 ? null : Date(days[0]),
                ["topModel"] = all.GroupBy(p => p.Key.Model).MaxBy(g => Sum(g).Output)?.Key,
                ["topProject"] = all.GroupBy(p => p.Key.Project).MaxBy(g => Sum(g).Total)?.Key,
                ["peakHour"] = all.GroupBy(p => p.Key.Hour).MaxBy(g => Sum(g).Output)?.Key,
            },
        };
    }
}
