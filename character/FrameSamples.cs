using System;
using System.Diagnostics;
using BepInEx.Logging;
using UnityEngine;

namespace HerosAdventureCoop;

// Used only by the opt-in QA configuration. Keep solo and connected samples separate.
internal sealed class FrameSamples
{
    private int frames;
    private double intervals, characterTicks;
    private float maximum;

    internal void Record(ManualLogSource log, bool connected, long ticks)
    {
        float interval = Time.unscaledDeltaTime;
        intervals += interval;
        maximum = Mathf.Max(maximum, interval);
        characterTicks += ticks;
        if (++frames < 120) return;
        log.LogInfo(FormattableString.Invariant($"CHARACTER TIMING peer={connected} frames={frames} meanFrameMs={1000 * intervals / frames:F2} maxFrameMs={1000 * maximum:F2} meanPresentationMs={1000 * characterTicks / Stopwatch.Frequency / frames:F3}"));
        frames = 0;
        intervals = characterTicks = 0;
        maximum = 0;
    }
}
