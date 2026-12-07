using System.Numerics;
using Content.Shared._City.Combat.Clash;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.Server._City.Combat.Clash;

public sealed partial class ClashSystem
{
    public const float ClashDistanceTolerance = 0.08f;
    public const float ClashSpacingSpeed = 6.5f;
    public const float ClashMobRadiusBuffer = 0.38f;
    public const float ClashWhiskerOffset = 0.22f;

    public const float InterceptPushOutDistance = 2.25f;
    public const float InterceptMinClashSeparation = 2.0f;
    public const float InterceptMinFighterSeparation = 1.15f;
    public const float InterceptMaxSlideDistance = 4.0f;
    public const float InterceptSlideSpeed = 8.5f;

    private static readonly float[] InterceptRadii = [2.25f, 3.0f, 1.75f];

    private readonly List<Vector2> _activeClashMidpoints = new();
    private readonly List<Vector2> _activeClashFighters = new();
    private readonly List<Vector2> _candidateDirs = new(12);

    /// <summary>
    /// Casts 3 parallel rays (center + side whiskers) against <see cref="CollisionGroup.MobMask"/>
    /// to measure how far <paramref name="mover"/> can slide in <paramref name="dir"/> without hitting walls or obstacles.
    /// </summary>
    private float GetUnobstructedDistance(
        EntityUid mover,
        Vector2 startPos,
        Vector2 dir,
        float maxDistance,
        MapId mapId)
    {
        if (maxDistance <= 0.001f || dir.LengthSquared() < 0.0001f)
            return 0f;

        dir = Vector2.Normalize(dir);
        var perp = new Vector2(-dir.Y, dir.X);
        var rayLen = maxDistance + ClashMobRadiusBuffer;
        var minHit = rayLen;

        for (var i = -1; i <= 1; i++)
        {
            var origin = startPos + perp * (i * ClashWhiskerOffset);
            var ray = new CollisionRay(origin, dir, (int) CollisionGroup.MobMask);
            foreach (var hit in _physics.IntersectRayWithPredicate(
                         mapId,
                         ray,
                         minHit,
                         uid => uid == mover,
                         returnOnFirstHit: false))
            {
                if (hit.Distance < minHit)
                    minHit = hit.Distance;
            }
        }

        return Math.Clamp(minHit - ClashMobRadiusBuffer, 0f, maxDistance);
    }

    private bool HasLineOfSight(
        Vector2 a,
        Vector2 b,
        MapId mapId,
        EntityUid ignoreA,
        EntityUid ignoreB)
    {
        var delta = b - a;
        var dist = delta.Length();
        if (dist < 0.05f)
            return true;

        var ray = new CollisionRay(a, delta / dist, (int) CollisionGroup.MobMask);
        foreach (var _ in _physics.IntersectRayWithPredicate(
                     mapId,
                     ray,
                     dist,
                     uid => uid == ignoreA || uid == ignoreB,
                     returnOnFirstHit: false))
        {
            return false;
        }

        return true;
    }

    private void ZeroVelocity(EntityUid uid)
    {
        if (!TerminatingOrDeleted(uid) && TryComp<PhysicsComponent>(uid, out var physics))
            _physics.SetLinearVelocity(uid, Vector2.Zero, body: physics);
    }

    private void SlideToOffset(EntityUid uid, Vector2 offset, float speed)
    {
        if (TerminatingOrDeleted(uid) || offset.LengthSquared() < 0.0004f)
            return;

        ZeroVelocity(uid);
        _throwing.TryThrow(
            uid,
            offset,
            speed,
            null,
            pushbackRatio: 0f,
            compensateFriction: true,
            recoil: false,
            animated: false,
            playSound: false,
            doSpin: false);
    }

    private static void AllocateSymmetricMoves(
        float desiredTotal,
        float availA,
        float availB,
        out float moveA,
        out float moveB)
    {
        moveA = MathF.Min(desiredTotal * 0.5f, availA);
        moveB = MathF.Min(desiredTotal * 0.5f, availB);

        var remaining = desiredTotal - (moveA + moveB);
        if (remaining <= 0.01f)
            return;

        var extraA = MathF.Min(remaining, availA - moveA);
        moveA += extraA;
        remaining -= extraA;

        if (remaining > 0.01f)
            moveB += MathF.Min(remaining, availB - moveB);
    }

    /// <summary>
    /// Adjusts two primary clashing fighters toward <see cref="SharedClashSystem.ClashTargetDistance"/> (1.5 tiles),
    /// redistributing distance to the unblocked fighter when one is against a wall and gracefully stopping in tight corridors.
    /// </summary>
    private void EnsureClashSpacing(EntityUid attacker, EntityUid defender)
    {
        var posA = _transform.GetMapCoordinates(attacker);
        var posB = _transform.GetMapCoordinates(defender);
        if (posA.MapId != posB.MapId)
            return;

        var delta = posB.Position - posA.Position;
        var dist = delta.Length();
        var axis = dist >= 0.01f
            ? delta / dist
            : _transform.GetWorldRotation(attacker).ToWorldVec();
        if (axis.LengthSquared() < 0.0001f)
            axis = new Vector2(1f, 0f);

        var diff = ClashTargetDistance - dist;
        if (MathF.Abs(diff) <= ClashDistanceTolerance)
        {
            ZeroVelocity(attacker);
            ZeroVelocity(defender);
            return;
        }

        // Too close -> move A along -axis and B along +axis; too far -> pull inward.
        var dirA = diff > 0f ? -axis : axis;
        var dirB = -dirA;
        var desired = MathF.Abs(diff);

        var availA = GetUnobstructedDistance(attacker, posA.Position, dirA, desired, posA.MapId);
        var availB = GetUnobstructedDistance(defender, posB.Position, dirB, desired, posB.MapId);
        AllocateSymmetricMoves(desired, availA, availB, out var moveA, out var moveB);

        if (moveA > 0.02f)
            SlideToOffset(attacker, dirA * moveA, ClashSpacingSpeed);
        else
            ZeroVelocity(attacker);

        if (moveB > 0.02f)
            SlideToOffset(defender, dirB * moveB, ClashSpacingSpeed);
        else
            ZeroVelocity(defender);
    }

    /// <summary>
    /// Pushes the round loser back up to <see cref="RoundPushDistance"/> (clamped by walls) and advances
    /// the winner only enough to preserve <see cref="SharedClashSystem.ClashTargetDistance"/>.
    /// </summary>
    private void ApplyRoundPushWithSpacing(
        EntityUid winner,
        ClashRollComponent? winnerRoll,
        EntityUid loser,
        ClashRollComponent? loserRoll)
    {
        var winnerCoords = _transform.GetMapCoordinates(winner);
        var loserCoords = _transform.GetMapCoordinates(loser);
        if (winnerCoords.MapId != loserCoords.MapId)
            return;

        var away = AwayFrom(loser, winner);
        var currentDist = (loserCoords.Position - winnerCoords.Position).Length();
        var actualLoserPush = GetUnobstructedDistance(loser, loserCoords.Position, away, RoundPushDistance, loserCoords.MapId);

        if (actualLoserPush > 0.02f)
        {
            SlideToOffset(loser, away * actualLoserPush, RoundPushSpeed);
            PushAssistersWithClearance(loserRoll, away, actualLoserPush, RoundPushSpeed);
        }

        var desiredWinnerAdvance = Math.Clamp(currentDist + actualLoserPush - ClashTargetDistance, 0f, RoundPushDistance);
        var actualWinnerAdvance = GetUnobstructedDistance(winner, winnerCoords.Position, away, desiredWinnerAdvance, winnerCoords.MapId);

        if (actualWinnerAdvance > 0.02f)
        {
            SlideToOffset(winner, away * actualWinnerAdvance, RoundPushSpeed);
            PushAssistersWithClearance(winnerRoll, away, actualWinnerAdvance, RoundPushSpeed);
        }
    }

    private void PushAssistersWithClearance(ClashRollComponent? roll, Vector2 dir, float maxDistance, float speed)
    {
        if (roll == null || maxDistance <= 0.02f)
            return;

        foreach (var assister in roll.Assisters)
        {
            if (TerminatingOrDeleted(assister))
                continue;

            var coords = _transform.GetMapCoordinates(assister);
            var dist = GetUnobstructedDistance(assister, coords.Position, dir, maxDistance, coords.MapId);
            if (dist > 0.02f)
                SlideToOffset(assister, dir * dist, speed);
        }
    }

    /// <summary>
    /// Pushes a newly started intercept clash out of the main clash and away from any other active
    /// clashes so intercept duels never stack on top of the main clash or each other.
    /// </summary>
    private void PositionInterceptClash(
        EntityUid incomingAssister,
        EntityUid disengagedAssister,
        EntityUid mainInitiator,
        EntityUid mainResponder)
    {
        var inCoords = _transform.GetMapCoordinates(incomingAssister);
        var disCoords = _transform.GetMapCoordinates(disengagedAssister);
        var mainACoords = _transform.GetMapCoordinates(mainInitiator);
        var mainBCoords = _transform.GetMapCoordinates(mainResponder);

        var mapId = inCoords.MapId;
        if (disCoords.MapId != mapId || mainACoords.MapId != mapId || mainBCoords.MapId != mapId)
        {
            EnsureClashSpacing(incomingAssister, disengagedAssister);
            return;
        }

        var posIn = inCoords.Position;
        var posDis = disCoords.Position;
        var mainMid = (mainACoords.Position + mainBCoords.Position) * 0.5f;
        var mainDelta = mainBCoords.Position - mainACoords.Position;
        var mainAxis = mainDelta.LengthSquared() >= 0.0001f ? Vector2.Normalize(mainDelta) : new Vector2(1f, 0f);
        var mainPerp = new Vector2(-mainAxis.Y, mainAxis.X);

        GatherActiveClashPositions(mapId, incomingAssister, disengagedAssister);

        var naturalVec = (posIn + posDis) * 0.5f - mainMid;
        if (naturalVec.LengthSquared() < 0.01f)
            naturalVec = posDis - mainMid;
        var naturalDir = naturalVec.LengthSquared() >= 0.0001f ? Vector2.Normalize(naturalVec) : mainPerp;

        BuildCandidatePushDirections(naturalDir, mainPerp, mainAxis);

        var pairVec = posDis - posIn;
        var naturalPairAxis = pairVec.LengthSquared() >= 0.0001f ? Vector2.Normalize(pairVec) : Vector2.Zero;

        var found = false;
        var bestScore = float.NegativeInfinity;
        var bestIn = posIn;
        var bestDis = posDis;

        foreach (var pushDir in _candidateDirs)
        {
            var tangentAxis = new Vector2(-pushDir.Y, pushDir.X);
            var radialAxis = naturalPairAxis != Vector2.Zero ? naturalPairAxis : pushDir;

            foreach (var radius in InterceptRadii)
            {
                var candMid = mainMid + pushDir * radius;

                for (var axisIdx = 0; axisIdx < 2; axisIdx++)
                {
                    var clashAxis = axisIdx == 0 ? tangentAxis : radialAxis;
                    var score = EvaluateInterceptCandidate(
                        mapId,
                        incomingAssister,
                        disengagedAssister,
                        posIn,
                        posDis,
                        mainMid,
                        naturalDir,
                        pushDir,
                        candMid,
                        clashAxis,
                        out var actualIn,
                        out var actualDis);

                    if (score == null || score.Value <= bestScore)
                        continue;

                    found = true;
                    bestScore = score.Value;
                    bestIn = actualIn;
                    bestDis = actualDis;
                }
            }
        }

        if (!found)
        {
            EnsureClashSpacing(incomingAssister, disengagedAssister);
            return;
        }

        var moveIn = bestIn - posIn;
        if (moveIn.LengthSquared() > 0.0004f)
            SlideToOffset(incomingAssister, moveIn, InterceptSlideSpeed);
        else
            ZeroVelocity(incomingAssister);

        var moveDis = bestDis - posDis;
        if (moveDis.LengthSquared() > 0.0004f)
            SlideToOffset(disengagedAssister, moveDis, InterceptSlideSpeed);
        else
            ZeroVelocity(disengagedAssister);

        var faceVec = bestDis - bestIn;
        if (faceVec.LengthSquared() >= 0.0001f)
        {
            FaceDirection(incomingAssister, faceVec);
            FaceDirection(disengagedAssister, -faceVec);
        }
    }

    private float? EvaluateInterceptCandidate(
        MapId mapId,
        EntityUid incomingAssister,
        EntityUid disengagedAssister,
        Vector2 posIn,
        Vector2 posDis,
        Vector2 mainMid,
        Vector2 naturalDir,
        Vector2 pushDir,
        Vector2 candMid,
        Vector2 clashAxis,
        out Vector2 actualIn,
        out Vector2 actualDis)
    {
        var halfSep = clashAxis * (ClashTargetDistance * 0.5f);
        var end1 = candMid - halfSep;
        var end2 = candMid + halfSep;

        var directCost = (end1 - posIn).LengthSquared() + (end2 - posDis).LengthSquared();
        var swappedCost = (end2 - posIn).LengthSquared() + (end1 - posDis).LengthSquared();
        var (idealIn, idealDis) = directCost <= swappedCost ? (end1, end2) : (end2, end1);

        actualIn = ClampTargetPosition(incomingAssister, posIn, idealIn, mapId);
        actualDis = ClampTargetPosition(disengagedAssister, posDis, idealDis, mapId);

        if (!HasLineOfSight(actualIn, actualDis, mapId, incomingAssister, disengagedAssister))
            return null;

        var actualPairDist = (actualDis - actualIn).Length();
        var actualMid = (actualIn + actualDis) * 0.5f;
        var distToMain = (actualMid - mainMid).Length();

        var minOtherClashDist = 99f;
        foreach (var otherMid in _activeClashMidpoints)
        {
            var d = (actualMid - otherMid).Length();
            if (d < minOtherClashDist)
                minOtherClashDist = d;
        }

        var minOtherFighterDist = 99f;
        foreach (var otherPos in _activeClashFighters)
        {
            var dIn = (actualIn - otherPos).Length();
            var dDis = (actualDis - otherPos).Length();
            var d = MathF.Min(dIn, dDis);
            if (d < minOtherFighterDist)
                minOtherFighterDist = d;
        }

        var travel = (actualIn - posIn).Length() + (actualDis - posDis).Length();

        var score = -MathF.Abs(actualPairDist - ClashTargetDistance) * 14f;
        if (actualPairDist < 1.0f)
            score -= (1.0f - actualPairDist) * 12f;

        score += MathF.Min(distToMain, InterceptPushOutDistance) * 8f;
        if (distToMain < 1.6f)
            score -= (1.6f - distToMain) * 30f;

        score += MathF.Min(minOtherClashDist, InterceptMinClashSeparation) * 10f;
        if (minOtherClashDist < InterceptMinClashSeparation)
            score -= (InterceptMinClashSeparation - minOtherClashDist) * 35f;

        if (minOtherFighterDist < InterceptMinFighterSeparation)
            score -= (InterceptMinFighterSeparation - minOtherFighterDist) * 25f;

        score += Vector2.Dot(pushDir, naturalDir) * 1.5f - travel * 0.6f;
        return score;
    }

    private Vector2 ClampTargetPosition(EntityUid mover, Vector2 start, Vector2 ideal, MapId mapId)
    {
        var delta = ideal - start;
        var rawDist = delta.Length();
        if (rawDist <= 0.02f)
            return start;

        var dir = delta / rawDist;
        var maxDist = MathF.Min(rawDist, InterceptMaxSlideDistance);
        var unobstructed = GetUnobstructedDistance(mover, start, dir, maxDist, mapId);
        return start + dir * unobstructed;
    }

    private void GatherActiveClashPositions(MapId mapId, EntityUid excludeA, EntityUid excludeB)
    {
        _activeClashMidpoints.Clear();
        _activeClashFighters.Clear();

        var query = EntityQueryEnumerator<ClashRollComponent>();
        while (query.MoveNext(out var uid, out var roll))
        {
            if (uid == excludeA || uid == excludeB)
                continue;

            var coords = _transform.GetMapCoordinates(uid);
            if (coords.MapId != mapId)
                continue;

            _activeClashFighters.Add(coords.Position);

            foreach (var assister in roll.Assisters)
            {
                if (assister == excludeA || assister == excludeB || TerminatingOrDeleted(assister))
                    continue;

                var assisterCoords = _transform.GetMapCoordinates(assister);
                if (assisterCoords.MapId == mapId)
                    _activeClashFighters.Add(assisterCoords.Position);
            }

            if (uid.Id < roll.Opponent.Id &&
                roll.Opponent != excludeA &&
                roll.Opponent != excludeB &&
                !TerminatingOrDeleted(roll.Opponent))
            {
                var oppCoords = _transform.GetMapCoordinates(roll.Opponent);
                if (oppCoords.MapId == mapId)
                    _activeClashMidpoints.Add((coords.Position + oppCoords.Position) * 0.5f);
            }
        }
    }

    private void BuildCandidatePushDirections(Vector2 naturalDir, Vector2 mainPerp, Vector2 mainAxis)
    {
        _candidateDirs.Clear();
        AddUniqueDirection(naturalDir);
        AddUniqueDirection(mainPerp);
        AddUniqueDirection(-mainPerp);
        AddUniqueDirection(Angle.FromDegrees(45).RotateVec(naturalDir));
        AddUniqueDirection(Angle.FromDegrees(-45).RotateVec(naturalDir));
        AddUniqueDirection(Angle.FromDegrees(90).RotateVec(naturalDir));
        AddUniqueDirection(Angle.FromDegrees(-90).RotateVec(naturalDir));
        AddUniqueDirection(Angle.FromDegrees(135).RotateVec(naturalDir));
        AddUniqueDirection(Angle.FromDegrees(-135).RotateVec(naturalDir));
        AddUniqueDirection(-naturalDir);
        AddUniqueDirection(mainAxis);
        AddUniqueDirection(-mainAxis);
    }

    private void AddUniqueDirection(Vector2 dir)
    {
        if (dir.LengthSquared() < 0.0001f)
            return;

        dir = Vector2.Normalize(dir);
        for (var i = 0; i < _candidateDirs.Count; i++)
        {
            if (Vector2.Dot(_candidateDirs[i], dir) > 0.985f)
                return;
        }

        _candidateDirs.Add(dir);
    }
}
