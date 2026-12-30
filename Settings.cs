namespace TimeToStop;

/// <summary>What the player chose in the mod's window, kept in settings.json next to the mod.</summary>
sealed class Settings
{
    /// <summary>The time until the game's own stop condition.</summary>
    public bool ShowStop { get; set; } = true;

    /// <summary>The time until the Action Queue's running step ends.</summary>
    public bool ShowQueueStep { get; set; } = true;

    /// <summary>The time until the "Loop until" the step is in ends.</summary>
    public bool ShowQueueLoop { get; set; } = true;

    /// <summary>"measuring time until ..." while a time is not known yet.</summary>
    public bool ShowMeasuring { get; set; } = true;
}
