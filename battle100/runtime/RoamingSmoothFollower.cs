using System;

namespace HerosAdventureCoop;

internal enum RoamingLocomotion : byte
{
    Idle = 0,
    Walk = 1,
    Run = 2
}

// Frame-rate-independent smooth world-space roaming follower with 3-state locomotion (Idle/Walk/Run).
// Guarantees zero walking-in-place: animation state is driven strictly by actual displacement
// (never kept alive by a stale Moving flag when target is stationary), with a 110ms stop hysteresis
// so continuous multi-tile runs never flicker to Idle between packets.
internal sealed class RoamingSmoothFollower
{
    internal const float TeleportSnapDistance = 4.5f;
    internal const float ArrivalEpsilon = 0.008f;
    internal const float MovingDeadband = 0.02f;
    internal const float MinMoveSpeed = 0.12f;
    internal const float RunCatchupDistance = 0.9f;
    internal const float StopHysteresisSec = 0.11f;
    internal const int QuantizeScale = 100;

    internal bool Initialized { get; private set; }
    internal int MapId { get; private set; }
    internal float CurrentX { get; private set; }
    internal float CurrentY { get; private set; }
    internal float CurrentZ { get; private set; }
    internal float TargetX { get; private set; }
    internal float TargetY { get; private set; }
    internal float TargetZ { get; private set; }
    internal RoamingLocomotion TargetLocomotion { get; private set; }
    internal RoamingLocomotion Locomotion { get; private set; }
    internal bool TargetMoving => TargetLocomotion != RoamingLocomotion.Idle;
    internal bool IsMoving => Locomotion != RoamingLocomotion.Idle;
    internal float FacingDx { get; private set; }
    internal float FacingDy { get; private set; } = -1f;

    private readonly float snapDistance;
    private float lastMotionAt = -10f;

    internal RoamingSmoothFollower(float snapDistance = TeleportSnapDistance)
    {
        this.snapDistance = snapDistance > 0f ? snapDistance : TeleportSnapDistance;
    }

    internal static int Quantize(float value) =>
        (int)Math.Clamp(Math.Round(value * QuantizeScale, MidpointRounding.AwayFromZero), -10_000_000, 10_000_000);

    internal static float Dequantize(int quantized) => quantized / (float)QuantizeScale;

    internal static RoamingLocomotion ClassifySenderLocomotion(
        float speedUnitsPerSec,
        float secondsSinceLastMotion,
        bool nativeIsRun,
        float runSpeedThreshold = 3.2f)
    {
        if (speedUnitsPerSec < 0.15f && secondsSinceLastMotion >= 0.08f)
            return RoamingLocomotion.Idle;
        if (speedUnitsPerSec < 0.15f && secondsSinceLastMotion < 0.08f)
            return nativeIsRun ? RoamingLocomotion.Run : RoamingLocomotion.Walk;
        return (nativeIsRun || speedUnitsPerSec >= runSpeedThreshold)
            ? RoamingLocomotion.Run
            : RoamingLocomotion.Walk;
    }

    internal void Reset()
    {
        Initialized = false;
        MapId = 0;
        CurrentX = CurrentY = CurrentZ = 0f;
        TargetX = TargetY = TargetZ = 0f;
        TargetLocomotion = RoamingLocomotion.Idle;
        Locomotion = RoamingLocomotion.Idle;
        FacingDx = 0f;
        FacingDy = -1f;
        lastMotionAt = -10f;
    }

    internal bool OnSample(int mapId, float targetX, float targetY, float targetZ, bool peerMoving, float nowSec) =>
        OnSample(mapId, targetX, targetY, targetZ, peerMoving ? RoamingLocomotion.Walk : RoamingLocomotion.Idle, nowSec);

    internal bool OnSample(int mapId, float targetX, float targetY, float targetZ, RoamingLocomotion peerLocomotion, float nowSec)
    {
        TargetLocomotion = peerLocomotion;

        if (!Initialized || mapId != MapId)
        {
            Initialized = true;
            MapId = mapId;
            CurrentX = TargetX = targetX;
            CurrentY = TargetY = targetY;
            CurrentZ = TargetZ = targetZ;
            Locomotion = RoamingLocomotion.Idle;
            lastMotionAt = nowSec - 1f;
            return true;
        }

        float dx = targetX - CurrentX;
        float dy = targetY - CurrentY;
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist > snapDistance)
        {
            CurrentX = TargetX = targetX;
            CurrentY = TargetY = targetY;
            CurrentZ = TargetZ = targetZ;
            Locomotion = RoamingLocomotion.Idle;
            lastMotionAt = nowSec - 1f;
            return true;
        }

        float targetDeltaX = targetX - TargetX;
        float targetDeltaY = targetY - TargetY;
        if (targetDeltaX * targetDeltaX + targetDeltaY * targetDeltaY > 0.0001f)
        {
            FacingDx = targetDeltaX;
            FacingDy = targetDeltaY;
            lastMotionAt = nowSec;
        }
        else if (dist > MovingDeadband)
        {
            FacingDx = dx;
            FacingDy = dy;
        }
        TargetX = targetX;
        TargetY = targetY;
        TargetZ = targetZ;
        return false;
    }

    internal void Step(float dtSec, float nowSec)
    {
        if (!Initialized) return;
        float dt = Math.Clamp(dtSec, 0f, 0.1f);
        float dx = TargetX - CurrentX;
        float dy = TargetY - CurrentY;
        float dz = TargetZ - CurrentZ;
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        float stepSpeed = 0f;

        if (dist > ArrivalEpsilon)
        {
            // Adaptive exponential smoothing: fluid at walk/run speeds, catches up cleanly on burst.
            float rate = dist > 1.2f ? 19f : (dist > 0.35f ? 15f : 12f);
            float alpha = dt > 0f ? 1f - MathF.Exp(-rate * dt) : 0f;
            float stepX = dx * alpha;
            float stepY = dy * alpha;
            float stepZ = dz * alpha;
            CurrentX += stepX;
            CurrentY += stepY;
            CurrentZ += stepZ;

            float stepDist = MathF.Sqrt(stepX * stepX + stepY * stepY);
            if (dt > 0.0001f) stepSpeed = stepDist / dt;

            float remX = TargetX - CurrentX;
            float remY = TargetY - CurrentY;
            float remDist = MathF.Sqrt(remX * remX + remY * remY);
            if (remDist <= ArrivalEpsilon)
            {
                CurrentX = TargetX;
                CurrentY = TargetY;
                CurrentZ = TargetZ;
                remDist = 0f;
            }

            if (stepSpeed >= MinMoveSpeed && dist > MovingDeadband)
            {
                FacingDx = dx;
                FacingDy = dy;
                lastMotionAt = nowSec;
            }
            dist = remDist;
        }
        else
        {
            CurrentX = TargetX;
            CurrentY = TargetY;
            CurrentZ = TargetZ;
            dist = 0f;
        }

        // Strictly displacement-driven: a stale TargetLocomotion > 0 can NEVER hold walk/run in place.
        bool activelyDisplacing = dist > MovingDeadband && stepSpeed >= MinMoveSpeed;
        bool withinHysteresis = (nowSec - lastMotionAt) < StopHysteresisSec;
        if (!activelyDisplacing && !withinHysteresis)
        {
            Locomotion = RoamingLocomotion.Idle;
        }
        else if (TargetLocomotion == RoamingLocomotion.Run || dist >= RunCatchupDistance)
        {
            Locomotion = RoamingLocomotion.Run;
        }
        else
        {
            Locomotion = RoamingLocomotion.Walk;
        }
    }
}
