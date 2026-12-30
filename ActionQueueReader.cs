using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Goals;

namespace TimeToStop;

/// <summary>What the queue does in one skill: the time until its step ends and, inside a "Loop until", until the loop ends.</summary>
/// <param name="ChecksEachStep">The loop looks at its goal after each step, not only after each round.</param>
readonly record struct QueueTimes(Timing Step, Timing Loop, bool ChecksEachStep);

/// <summary>When a step or loop ends.</summary>
/// <param name="Has">It has a goal that can be timed.</param>
/// <param name="Seconds">The time left, or null while it is still measured.</param>
/// <param name="Reached">A loop's goal is reached: it ends as soon as the queue looks at it again.</param>
readonly record struct Timing(bool Has, double? Seconds, bool Reached);

/// <summary>
/// Reads the Action Queue mod (by falorfrozen) when it is installed: which steps run and how much of their goals is
/// left. Everything goes through reflection, so this mod works without it, and a part that another version of it does
/// not have only leaves out the goals that need it.
/// </summary>
sealed class ActionQueueReader
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    /// <summary>A loop is measured from round to round, and rounds can take minutes.</summary>
    const double LoopWindow = 3600;
    /// <summary>How many seconds a step's goal gets to show its rate before the step's other goals are shown without it.</summary>
    const double MeasuringTime = 120;

    readonly Type _queue;
    readonly Type _step;
    readonly Type _goal;
    readonly Type? _mastery;
    readonly Type? _techniques;
    readonly Dictionary<(string Name, int Count), MethodInfo?> _methods = new();
    readonly Dictionary<object, Estimate> _estimates = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<object, int> _rounds = new(ReferenceEqualityComparer.Instance);

    /// <summary>When a goal was first looked at, and in which round of its loop.</summary>
    readonly Dictionary<object, (double Time, int Round)> _started = new(ReferenceEqualityComparer.Instance);

    /// <summary>What the queue does now, by the id of the skill that does it.</summary>
    public Dictionary<string, QueueTimes> Now { get; } = new();

    ActionQueueReader(Type queue, Type step, Type goal)
    {
        (_queue, _step, _goal) = (queue, step, goal);
        _mastery = queue.Assembly.GetType("ActionQueue.Mastery");
        _techniques = queue.Assembly.GetType("ActionQueue.Techniques");
    }

    /// <summary>The reader, or null when the Action Queue mod is not loaded. Throws when it is one this mod does not know.</summary>
    public static ActionQueueReader? Find()
    {
        Assembly? mod = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "ActionQueue");
        if (mod == null) return null;
        Type queue = Need(mod.GetType("ActionQueue.Queue"), "Queue");
        Type step = Need(mod.GetType("ActionQueue.Step"), "Step");
        Type goal = Need(mod.GetType("ActionQueue.IGoal"), "IGoal");
        foreach (string name in new[] { "Running", "Steps" }) Need(queue.GetProperty(name, All), name);
        foreach (string name in new[] { "Entity", "Others", "IsMember", "IsLoop" }) Need(step.GetProperty(name, All), name);
        foreach (string name in new[] { "Run", "Seconds", "LoopSeconds", "LoopRounds" }) Need(step.GetField(name, All), name);
        foreach (string name in new[] { "Until", "Amount", "Subject" }) Need(goal.GetProperty(name, All), name);
        return new ActionQueueReader(queue, step, goal);
    }

    static T Need<T>(T? part, string name) where T : class => part ?? throw new MissingMemberException("ActionQueue", name);

    /// <summary>Forgets every rate (the game computed offline progress: the clock and the counts no longer go together).</summary>
    public void Clear()
    {
        Now.Clear();
        _estimates.Clear();
        _rounds.Clear();
        _started.Clear();
    }

    /// <summary>Looks at the running steps. Call a few times per second, also while no footer is shown, so rates are ready.</summary>
    public void Look(Game game, double now)
    {
        Now.Clear();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (_queue.GetProperty("Running", All)!.GetValue(null) is true
            && _queue.GetProperty("Steps", All)!.GetValue(null) is IEnumerable steps)
        {
            object? loop = null;
            Timing loopTime = default;
            foreach (object step in steps.Cast<object>().ToArray())
            {
                // a running loop's own steps come right after it
                bool running = Field(step, "Run")?.ToString() == "Running";
                if (!Is(step, "IsMember"))
                {
                    // (looked at also while its steps wait, so what was measured is kept)
                    loop = running && Is(step, "IsLoop") ? step : null;
                    loopTime = loop != null ? Time(game, loop, now, seen, isLoop: true) : default;
                }
                if (!running || Is(step, "IsLoop") || Get(step, "Entity") is not string skill) continue;
                Timing time = Time(game, step, now, seen, isLoop: false);
                if (time.Has || loopTime.Has) Now[skill] = new QueueTimes(time, loopTime, loop != null && Get(loop, "CheckEach") is true);
            }
        }
        foreach (object gone in _estimates.Keys.Where(k => !seen.Contains(k)).ToList()) { _estimates.Remove(gone); _rounds.Remove(gone); _started.Remove(gone); }
    }

    /// <summary>
    /// The time until the first of a step's (or loop's) goals is reached. While another of its goals is still measured
    /// that one may turn out to be sooner, so a long time waits for it, but not for ever: it may be a goal that never moves.
    /// </summary>
    Timing Time(Game game, object step, double now, HashSet<object> seen, bool isLoop)
    {
        bool has = false, measuring = false, reached = false;
        double? soonest = null;
        int goals = 0;
        foreach (object goal in ((IEnumerable)Get(step, "Others")!).Cast<object>().Prepend(step))
        {
            goals++;
            double? seconds;
            if (Until(goal) == "Minutes")
            {
                seconds = Amount(goal) * 60 - (double)Field(step, isLoop ? "LoopSeconds" : "Seconds")!;
                reached |= seconds <= 0;
            }
            else
            {
                double? left;
                // (a part of the mod that is not as this one knows it: that goal is left out)
                try { left = isLoop ? LoopLeft(game, step, goal) : Left(game, step, goal); }
                catch (Exception) { left = null; }
                reached |= left <= 0;
                if (left is not > 0) continue;
                seen.Add(goal);
                seconds = Measure(step, goal, left.Value, now, isLoop);
                measuring |= seconds == null && !WaitedEnough(step, goal, now, isLoop);
            }
            has = true;
            if (seconds is { } s && !(soonest <= s)) soonest = Math.Max(0, s);
        }
        // A loop only ends between its steps or rounds, also when its goal is reached before that.
        if (isLoop && reached) return new Timing(true, null, true);
        if (measuring && (isLoop || soonest > MeasuringTime)) soonest = null;
        // Until the rate is measured: the queue's own estimate, from the recipe's time (it has none for several goals).
        if (has && soonest == null && !isLoop && goals == 1) soonest = OwnEstimate(step);
        return new Timing(has, soonest, false);
    }

    double? Measure(object step, object goal, double left, double now, bool isLoop)
    {
        if (!_estimates.TryGetValue(goal, out Estimate? estimate))
        {
            _estimates[goal] = estimate = isLoop ? new Estimate(LoopWindow) : new Estimate();
            _started[goal] = (now, isLoop ? Rounds(step) : 0);
        }
        if (!isLoop) estimate.Observe(now, left);
        // Only as a round ends: inside a round a goal can stand still for minutes and then move all at once.
        else if (!_rounds.TryGetValue(goal, out int last) || last != Rounds(step)) { _rounds[goal] = Rounds(step); estimate.Observe(now, left); }
        return estimate.SecondsLeft(now);
    }

    /// <summary>A goal had the time it needs to be measured, so it does not move, or hardly.</summary>
    bool WaitedEnough(object step, object goal, double now, bool isLoop) =>
        isLoop ? Rounds(step) - _started[goal].Round > 2 : now - _started[goal].Time > MeasuringTime;

    int Rounds(object loop) => (int)Field(loop, "LoopRounds")!;

    /// <summary>How much of a step's goal is left, in the goal's own unit; null when it cannot be counted.</summary>
    double? Left(Game game, object step, object goal) => Until(goal) switch
    {
        "Item" => Amount(goal) - Count("Counted", game, step, goal),
        "Made" => Amount(goal) - Count("Made", step, goal),
        "Times" => Amount(goal) - Count("Times", step, goal),
        "Spent" => Amount(goal) - Count("Spent", step, goal),
        "Event" => Amount(goal) - Count("Seen", step, goal),
        "Nodes" => Math.Min(Amount(goal), Math.Max(1, Count("MostNodes", game, Get(step, "TargetId"), Subject(goal) == "major") ?? double.MaxValue))
            - Count("Nodes", game, step, goal),
        "ItemLeft" => Count("Owned", game, goal) - Amount(goal),
        "FoodRunsOut" => Count("FoodLeft", game, step),
        "ToolRunsOut" => Count("ToolLeft", game, step, goal),
        _ => LeftInGame(game, goal),
    };

    /// <summary>The same for a loop, which counts some goals in its own way.</summary>
    double? LoopLeft(Game game, object loop, object goal) => Until(goal) switch
    {
        "Times" => Amount(goal) - Rounds(loop),
        "Item" => Amount(goal) - LoopOwned(game, loop, goal),
        "ItemLeft" => LoopOwned(game, loop, goal) - Amount(goal),
        "ToolBelow" => Count("InToolbelts", game, Subject(goal)) - (Amount(goal) - 1),
        _ => LeftInGame(game, goal),
    };

    double? LoopOwned(Game game, object loop, object goal) => Count("OwnedOrBelted", game, goal, loop) ?? Count("Owned", game, goal);

    /// <summary>The goals that read the same for a step and a loop.</summary>
    double? LeftInGame(Game game, object goal)
    {
        switch (Until(goal))
        {
            case "Currency":
                return Amount(goal) - Count("Money", game, goal);
            case "Level":
                if (Experience(game, Subject(goal)) is not { } skill) return null;
                // (a technique's goal ends at its cap; a skill's goal above the cap is never reached)
                int level = (int)Amount(goal);
                if (level > skill.LevelCap && !IsTechnique(Subject(goal))) return null;
                return skill.Table.GetXpForLevel(Math.Min(level, skill.LevelCap)) - skill.Xp;
            case "ToolAtLeast":
                return Count("BeltTarget", game, goal) - Count("InToolbelts", game, Subject(goal));
            case "Mastery":
                object? task = _mastery?.GetMethod("Find", All)?.Invoke(null, new object[] { Subject(goal) });
                object? active = task == null ? null : Get(task, "Active");
                if (active == null) return null;
                if (Get(active, "ActiveGoal") is IActiveGoal counter) return 1 - counter.ProgressPercent;
                return Get(active, "ConditionGoal") is { } condition && Get(condition, "ProgressPercent") is double done ? 1 - done : null;
            default:
                return null;   // (a step that stops by itself: the game's own line says when)
        }
    }

    /// <summary>The experience a level goal is about: an Agility technique's, or that of the skill with this name.</summary>
    IExperience? Experience(Game game, string subject)
    {
        if (IsTechnique(subject))
            return _techniques?.GetMethod("Find", All)?.Invoke(null, new object[] { game, subject }) is { } technique ? Get(technique, "Experience") as IExperience : null;
        PropertyInfo? skills = typeof(Game).GetProperty("LeveledEntities");
        PropertyInfo? experience = skills?.PropertyType.GetGenericArguments().FirstOrDefault()?.GetProperty("Experience");
        if (experience == null || skills!.GetValue(game) is not IEnumerable all) return null;
        foreach (object skill in all)
            if (skill is GameEntity entity && entity.DisplayName.Text == subject) return experience.GetValue(skill) as IExperience;
        return null;
    }

    static bool IsTechnique(string subject) => subject.StartsWith("technique:", StringComparison.Ordinal);

    double? OwnEstimate(object step)
    {
        try { return Method("Estimate", 1)?.Invoke(null, new[] { step }) is ITuple { Length: > 0 } t && t[0] is double seconds ? seconds : null; }
        catch (TargetInvocationException) { return null; }
    }

    /// <summary>One of the queue's own counters; null when this version has none like it or it does not apply.</summary>
    double? Count(string name, params object?[] args) =>
        Method(name, args.Length)?.Invoke(null, args) is { } n ? Convert.ToDouble(n) : null;

    /// <summary>
    /// The queue's method with this name and number of parameters. Where there are two (one for a step, one for any
    /// goal; one for a goal, one for an item's id) it is the one for any goal.
    /// </summary>
    MethodInfo? Method(string name, int count)
    {
        if (_methods.TryGetValue((name, count), out MethodInfo? known)) return known;
        var found = _queue.GetMethods(All).Where(m => m.Name == name && m.GetParameters().Length == count).ToList();
        return _methods[(name, count)] = found.Count <= 1 ? found.FirstOrDefault() : found.FirstOrDefault(m => m.GetParameters().Any(p => p.ParameterType == _goal));
    }

    string Until(object goal) => _goal.GetProperty("Until")!.GetValue(goal)!.ToString()!;
    double Amount(object goal) => (double)_goal.GetProperty("Amount")!.GetValue(goal)!;
    string Subject(object goal) => (string?)_goal.GetProperty("Subject")!.GetValue(goal) ?? "";
    bool Is(object step, string name) => _step.GetProperty(name, All)!.GetValue(step) is true;
    object? Field(object step, string name) => _step.GetField(name, All)!.GetValue(step);
    static object? Get(object from, string name) => from.GetType().GetProperty(name, All)?.GetValue(from);
}
