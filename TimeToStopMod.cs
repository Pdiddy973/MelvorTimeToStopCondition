using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using GamesByMalcs.Melvor2.Components.ActionUntilX;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Components.Trackers;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Goals;
using GamesByMalcs.Melvor2.Localization;
using Godot;
using MelvorModLoader;

namespace TimeToStop;

/// <summary>
/// Adds "· 12m 30s until stop" to the skill footer's "until ... depleted" line while the action has a stop
/// condition (reach a level, make N, own N, spend N, keep N). The time comes from how fast the stop's
/// progress has moved over the last few minutes. While the Action Queue mod runs the skill, the time until its step
/// (and the loop the step is in) ends is added the same way.
/// </summary>
public class TimeToStopMod : IMod
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly PropertyInfo? s_tracker = typeof(BaseTrackerRateView).GetProperty("Tracker", Private);
    static readonly PropertyInfo? s_label = typeof(TrackerBankView).GetProperty("TimeUntilDepletionLabel", Private);
    static readonly PropertyInfo? s_depleted = typeof(TrackerBankView).GetProperty("TimeUntilDepleted", Private);

    static readonly LocalizedString s_untilStop = new(Lang.T("{0:numbertime(h):abbr auto noless} until stop"));
    static readonly LocalizedString s_measuring = new(Lang.T("measuring time until stop"));
    static readonly LocalizedString s_untilStep = new(Lang.T("{0:numbertime(h):abbr auto noless} until queue step ends"));
    static readonly LocalizedString s_measuringStep = new(Lang.T("measuring time until queue step ends"));
    static readonly LocalizedString s_untilLoop = new(Lang.T("{0:numbertime(h):abbr auto noless} until queue loop ends"));
    static readonly LocalizedString s_measuringLoop = new(Lang.T("measuring time until queue loop ends"));
    static readonly LocalizedString s_lastRound = new(Lang.T("queue loop ends after this round"));
    static readonly LocalizedString s_lastStep = new(Lang.T("queue loop ends after this step"));
    const string Separator = " · ";
    const string BaseMeta = "time_to_stop_base";
    const string WrittenMeta = "time_to_stop_written";

    ModContext _ctx = null!;
    Settings _settings = new();
    string _settingsFile = "";
    int _frame;
    readonly List<TrackerBankView> _views = new();
    readonly Dictionary<object, Estimate> _estimates = new(ReferenceEqualityComparer.Instance);
    readonly HashSet<string> _told = new();
    ActionQueueReader? _queue;
    bool _queueUnknown;
    double _queueLooked = double.MinValue;
    int _queueFailures;
    bool _wasPaused;
    double _lastTick = double.NaN;

    public void OnLoad(ModContext ctx)
    {
        _ctx = ctx;
        _settingsFile = Path.Combine(ctx.Directory, "settings.json");
        try { if (File.Exists(_settingsFile)) _settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(_settingsFile)) ?? new Settings(); }
        catch (Exception e) { ctx.Log("settings.json could not be read, using the defaults: " + e.Message); }
        try { AddWindow(); }
        catch (Exception e) when (e is MissingMethodException or TypeLoadException) { ctx.Log("The settings window needs Melvor Mod Loader 0.3.1 or newer."); }
        if (s_tracker == null || s_label == null || s_depleted == null)
            ctx.Log("This game version's skill footer is not the one this mod knows: no time until stop will be shown.");
        ctx.Frame += Tick;
        // (the loader's Frame is not raised while the game computes offline progress; this one is)
        ctx.Tree.ProcessFrame += () => { if (GameAccess.IsComputingOffline) _wasPaused = true; };
    }

    /// <summary>On its own, so an older loader without ModWindow fails inside the try above.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    void AddWindow() => _ = new SettingsWindow(_ctx, _settings, () => _queue != null && !_queueUnknown, SaveSettings);

    void SaveSettings()
    {
        try { File.WriteAllText(_settingsFile, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception e) { _ctx.Log("settings.json could not be written: " + e.Message); }
    }

    /// <summary>Every frame the text; once a second a fresh search for the footers.</summary>
    void Tick()
    {
        if (s_tracker == null || s_label == null || s_depleted == null) return;
        try
        {
            if (++_frame % 60 == 1) FindViews();
            double now = Time.GetTicksMsec() / 1000.0;
            // Offline progress puts hours of gains into seconds, so nothing measured before it counts any more.
            if (_wasPaused || now - _lastTick > 10) { _estimates.Clear(); _queue?.Clear(); }
            _wasPaused = false;
            _lastTick = now;
            LookAtQueue(now);
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (TrackerBankView view in _views)
                if (GodotObject.IsInstanceValid(view)) Update(view, now, seen);
            foreach (object stop in _estimates.Keys.Where(k => !seen.Contains(k)).ToList()) _estimates.Remove(stop);
        }
        catch (Exception e) { Once("the time until stop could not be shown: " + e.Message); }
    }

    /// <summary>Five times a second what the Action Queue mod is doing. Whatever goes wrong here, the game's own stops still work.</summary>
    void LookAtQueue(double now)
    {
        if (_queueUnknown || now - _queueLooked < 0.2) return;
        // (it can be loaded after this mod, so it is looked for again until it is there)
        if (_queue == null)
        {
            if (_frame % 60 != 1) return;
            try { _queue = ActionQueueReader.Find(); }
            catch (Exception e)
            {
                _queueUnknown = true;
                Once("This version of the Action Queue mod cannot be read, so no time until its steps end will be shown: " + e.Message);
            }
            if (_queue == null) return;
        }
        _queueLooked = now;
        try
        {
            if (GameAccess.CurrentGame is { } game) _queue.Look(game, now);
            else _queue.Clear();
            _queueFailures = 0;
        }
        catch (Exception e)
        {
            // One failed look is made up for by the next; only when none works for a while is it given up.
            _queue.Now.Clear();
            if (++_queueFailures < 50) return;
            _queueUnknown = true;
            Once("The Action Queue mod could not be read, so no time until its steps end will be shown: " + e.Message);
        }
    }

    void FindViews()
    {
        _views.Clear();
        if (Engine.GetMainLoop() is SceneTree tree) Collect(tree.Root);
    }

    void Collect(Node node)
    {
        if (node is TrackerBankView view) { _views.Add(view); return; }
        foreach (Node child in node.GetChildren(includeInternal: true)) Collect(child);
    }

    /// <summary>
    /// Writes the game's depletion text followed by the times until the stops into the game's own label.
    /// The game's text is kept aside, so it is put back as it was once there is no stop.
    /// </summary>
    void Update(TrackerBankView view, double now, HashSet<object> seen)
    {
        if (s_label!.GetValue(view) is not Label label) return;
        bool depletionShown = s_depleted!.GetValue(view) is double t && t < double.MaxValue;

        string written = label.HasMeta(WrittenMeta) ? label.GetMeta(WrittenMeta).AsString() : "";
        if (label.Text != written) label.SetMeta(BaseMeta, label.Text);
        string game = label.HasMeta(BaseMeta) ? label.GetMeta(BaseMeta).AsString() : label.Text;

        var tracker = s_tracker!.GetValue(view) as TrackerComponent;
        var mine = new List<string>();
        if (Stop(tracker) is { } stop)
        {
            seen.Add(stop);
            if (!_estimates.TryGetValue(stop, out Estimate? estimate)) _estimates[stop] = estimate = new Estimate();
            estimate.Observe(now, 1 - Progress(stop));
            if (_settings.ShowStop) Add(mine, estimate.SecondsLeft(now), s_untilStop, s_measuring);
        }
        if (_queue != null && tracker?.Entity is { } skill && _queue.Now.TryGetValue(skill.Id, out QueueTimes queue))
        {
            // (a loop's steps are often over before they are measured: then only the loop's time is shown)
            bool loop = queue.Loop.Has && _settings.ShowQueueLoop;
            if (queue.Step.Has && _settings.ShowQueueStep && (queue.Step.Seconds != null || !loop)) Add(mine, queue.Step.Seconds, s_untilStep, s_measuringStep);
            if (loop && queue.Loop.Reached) mine.Add((queue.ChecksEachStep ? s_lastStep : s_lastRound).Format());
            else if (loop) Add(mine, queue.Loop.Seconds, s_untilLoop, s_measuringLoop);
        }
        if (mine.Count == 0)
        {
            if (written != "")
            {
                label.Text = game;
                label.Visible = depletionShown;
                label.SetMeta(WrittenMeta, "");
            }
            return;
        }

        if (depletionShown) mine.Insert(0, game);
        string text = string.Join(Separator, mine);
        if (label.Text != text) label.Text = text;
        label.SetMeta(WrittenMeta, text);
        if (!label.Visible) label.Visible = true;
    }

    /// <summary>Adds a time, or that it is still measured when the player wants to see that.</summary>
    void Add(List<string> texts, double? seconds, LocalizedString until, LocalizedString measuring)
    {
        if (seconds is { } s) texts.Add(until.Format(s / 3600.0));
        else if (_settings.ShowMeasuring) texts.Add(measuring.Format());
    }

    /// <summary>The stop condition or goal of the footer's skill, or null when it has none or it is already met.</summary>
    static object? Stop(TrackerComponent? tracker)
    {
        if (tracker?.Entity?.Components == null) return null;
        foreach (var component in tracker.Entity.Components.Values)
        {
            if (component is not ActionUntilXComponent untilX) continue;
            if (untilX.StopCondition is { IsMet: false } condition) return condition;
            if (untilX.StopGoal is { ProgressPercent: < 1 } goal) return goal;
        }
        return null;
    }

    /// <summary>
    /// How far the stop is, from 0 to 1. A level stop is counted in XP, because the game's own bar
    /// for it can count in whole levels.
    /// </summary>
    static double Progress(object stop)
    {
        if (stop is Condition condition)
        {
            Type type = condition.GetType();
            if (type.Name == "LevelCondition"
                && type.GetProperty("Level")?.GetValue(condition) is int level
                && type.GetProperty("Component")?.GetValue(condition) is ExperienceComponent skill)
            {
                double target = skill.Table.GetXpForLevel(level);
                if (target > 0) return skill.Xp / target;
            }
            return condition.ProgressPercent;
        }
        return stop is IActiveGoal goal ? goal.ProgressPercent : 0;
    }

    void Once(string message)
    {
        if (_told.Add(message)) _ctx.Log(message);
    }
}
