using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
/// progress has moved over the last few minutes.
/// </summary>
public class TimeToStopMod : IMod
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly PropertyInfo? s_tracker = typeof(BaseTrackerRateView).GetProperty("Tracker", Private);
    static readonly PropertyInfo? s_label = typeof(TrackerBankView).GetProperty("TimeUntilDepletionLabel", Private);
    static readonly PropertyInfo? s_depleted = typeof(TrackerBankView).GetProperty("TimeUntilDepleted", Private);

    static readonly LocalizedString s_untilStop = new(Lang.T("{0:numbertime(h):abbr auto noless} until stop"));
    static readonly LocalizedString s_measuring = new(Lang.T("measuring time until stop"));
    const string Separator = " · ";
    const string BaseMeta = "time_to_stop_base";
    const string WrittenMeta = "time_to_stop_written";

    ModContext _ctx = null!;
    int _frame;
    readonly List<TrackerBankView> _views = new();
    readonly Dictionary<object, Estimate> _estimates = new(ReferenceEqualityComparer.Instance);
    readonly HashSet<string> _told = new();

    public void OnLoad(ModContext ctx)
    {
        _ctx = ctx;
        if (s_tracker == null || s_label == null || s_depleted == null)
            ctx.Log("This game version's skill footer is not the one this mod knows: no time until stop will be shown.");
        ctx.Frame += Tick;
    }

    /// <summary>Every frame the text; once a second a fresh search for the footers.</summary>
    void Tick()
    {
        if (s_tracker == null || s_label == null || s_depleted == null) return;
        if (GameAccess.IsComputingOffline) { _estimates.Clear(); return; }
        try
        {
            if (++_frame % 60 == 1) FindViews();
            double now = Time.GetTicksMsec() / 1000.0;
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (TrackerBankView view in _views)
                if (GodotObject.IsInstanceValid(view)) Update(view, now, seen);
            foreach (object stop in _estimates.Keys.Where(k => !seen.Contains(k)).ToList()) _estimates.Remove(stop);
        }
        catch (Exception e) { Once("the time until stop could not be shown: " + e.Message); }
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
    /// Writes the game's depletion text followed by the time until stop into the game's own label.
    /// The game's text is kept aside, so it is put back as it was once there is no stop.
    /// </summary>
    void Update(TrackerBankView view, double now, HashSet<object> seen)
    {
        if (s_label!.GetValue(view) is not Label label) return;
        bool depletionShown = s_depleted!.GetValue(view) is double t && t < double.MaxValue;

        string written = label.HasMeta(WrittenMeta) ? label.GetMeta(WrittenMeta).AsString() : "";
        if (label.Text != written) label.SetMeta(BaseMeta, label.Text);
        string game = label.HasMeta(BaseMeta) ? label.GetMeta(BaseMeta).AsString() : label.Text;

        object? stop = Stop(s_tracker!.GetValue(view) as TrackerComponent);
        if (stop == null)
        {
            if (written != "")
            {
                label.Text = game;
                label.Visible = depletionShown;
                label.SetMeta(WrittenMeta, "");
            }
            return;
        }

        seen.Add(stop);
        if (!_estimates.TryGetValue(stop, out Estimate? estimate)) _estimates[stop] = estimate = new Estimate();
        estimate.Observe(now, Progress(stop));
        double? seconds = estimate.SecondsLeft(now);
        string mine = seconds is { } s ? s_untilStop.Format(s / 3600.0) : s_measuring.Format();

        string text = depletionShown ? game + Separator + mine : mine;
        if (label.Text != text) label.Text = text;
        label.SetMeta(WrittenMeta, text);
        if (!label.Visible) label.Visible = true;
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

    /// <summary>
    /// The rate the progress moves at, taken between the moments it changed over the last few minutes,
    /// so it follows changes in speed (a new tool, a potion running out).
    /// </summary>
    sealed class Estimate
    {
        const double Window = 300;
        readonly List<(double Time, double Progress)> _changes = new();
        double _last = double.NaN;

        public void Observe(double now, double progress)
        {
            if (double.IsNaN(progress)) return;
            if (!double.IsNaN(_last) && progress < _last) _changes.Clear();
            if (double.IsNaN(_last) || progress != _last) _changes.Add((now, progress));
            _last = progress;
            while (_changes.Count > 3 && _changes[1].Time < now - Window) _changes.RemoveAt(0);
        }

        /// <summary>Seconds until the progress reaches 1, counting down between changes; null until two changes are seen.</summary>
        public double? SecondsLeft(double now)
        {
            if (_changes.Count < 3) return null;
            var first = _changes[1];
            var last = _changes[^1];
            double rate = (last.Progress - first.Progress) / (last.Time - first.Time);
            if (rate <= 0 || double.IsInfinity(rate)) return null;
            return Math.Max(0, (1 - last.Progress) / rate - (now - last.Time));
        }
    }
}
