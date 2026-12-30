// Signatures of the game types the mod uses, so it can be built without the game installed.
using System;
using System.Collections.ObjectModel;
using Godot;

namespace GamesByMalcs.Melvor2.Localization
{
    public class LocalizedString
    {
        public LocalizedString(string message) => throw null!;
        public string Text => throw null!;
        public string Format(params object?[] args) => throw null!;
    }
}

namespace GamesByMalcs.Melvor2.CustomControls
{
    public class PanelContainerPopup : PanelContainer
    {
        public event EventHandler? Closed { add => throw null!; remove => throw null!; }
        public void Open() => throw null!;
        public void Close() => throw null!;
    }
}

namespace GamesByMalcs.Melvor2.Entities
{
    public abstract class GameEntity
    {
        public abstract Localization.LocalizedString DisplayName { get; }
        public string Id => throw null!;
        public ReadOnlyDictionary<string, Components.GameComponent> Components => throw null!;
    }
}

namespace GamesByMalcs.Melvor2.Components
{
    public abstract class GameComponent
    {
        public Entities.GameEntity Entity => throw null!;
    }
}

namespace GamesByMalcs.Melvor2.Conditions
{
    public abstract class Condition
    {
        public abstract bool IsMet { get; }
        public abstract double ProgressPercent { get; }
    }
}

namespace GamesByMalcs.Melvor2.Goals
{
    public interface IActiveGoal
    {
        double ProgressPercent { get; }
    }
}

namespace GamesByMalcs.Melvor2.Components.ActionUntilX
{
    public abstract class ActionUntilXComponent : GameComponent
    {
        public Conditions.Condition? StopCondition => throw null!;
        public Goals.IActiveGoal? StopGoal => throw null!;
    }
}

namespace GamesByMalcs.Melvor2.Components.Experience
{
    public interface IExperienceTable
    {
        double GetXpForLevel(int level);
    }

    public interface IExperience
    {
        double Xp { get; }
        int LevelCap { get; }
        IExperienceTable Table { get; }
    }

    public class ExperienceComponent
    {
        public double Xp => throw null!;
        public IExperienceTable Table => throw null!;
    }
}

namespace GamesByMalcs.Melvor2.Components.Trackers
{
    public class TrackerComponent : GameComponent
    {
    }

    public abstract class BaseTrackerRateView : HBoxContainer
    {
    }

    public class TrackerBankView : BaseTrackerRateView
    {
    }
}

namespace GamesByMalcs.Melvor2
{
    public class Game
    {
    }
}
