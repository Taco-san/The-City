using System.Numerics;
using Content.Client.Animations;
using Content.Shared._City.Combat;
using Content.Shared.Weapons.Melee;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Animations;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._City.Combat;

/// <summary>
/// Client half of the clash system. The shared base predicts the AttemptMeleeEvent cancellation;
/// this adds the wind-up telegraph, clash roll overlays, and defender guard animation.
/// </summary>
public sealed partial class ClashSystem : SharedClashSystem
{
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private AnimationPlayerSystem _animation = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const string ClashGuardBraceKey = "city-clash-guard-brace";
    private const string ClashGuardAnimationKey = "city-clash-guard";
    private static readonly EntProtoId ClashGuardEffect = "CityClashGuardEffect";

    public override void Initialize()
    {
        base.Initialize();
        _overlay.AddOverlay(new ClashTelegraphOverlay());
        _overlay.AddOverlay(new ClashRollOverlay());

        SubscribeNetworkEvent<ClashGuardEvent>(OnClashGuard);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<ClashTelegraphOverlay>();
        _overlay.RemoveOverlay<ClashRollOverlay>();
    }

    private void OnClashGuard(ClashGuardEvent ev)
    {
        if (!TryGetEntity(ev.Defender, out var defender) ||
            !TryComp<TransformComponent>(defender.Value, out var defenderXform) ||
            defenderXform.MapID == MapId.Nullspace)
            return;

        var parentRot = defenderXform.ParentUid.IsValid()
            ? _transform.GetWorldRotation(defenderXform.ParentUid)
            : Angle.Zero;
        var localAngle = ev.Direction - parentRot;
        var forward = localAngle.RotateVec(new Vector2(0f, -1f));

        _animation.Stop(defender.Value, ClashGuardBraceKey);
        _animation.Play(defender.Value, GetBraceAnimation(-forward), ClashGuardBraceKey);

        if (!TryGetEntity(ev.Weapon, out var weapon) ||
            weapon.Value == defender.Value ||
            !TryComp<SpriteComponent>(weapon.Value, out var weaponSprite) ||
            !TryComp<MeleeWeaponComponent>(weapon.Value, out var melee))
            return;

        var effectUid = Spawn(ClashGuardEffect, defenderXform.Coordinates);
        if (!TryComp<SpriteComponent>(effectUid, out var effectSprite))
            return;

        _sprite.CopySprite((weapon.Value, weaponSprite), (effectUid, effectSprite));
        _sprite.SetDrawDepth((effectUid, effectSprite), (int) DrawDepth.Effects);
        _sprite.SetVisible((effectUid, effectSprite), true);

        var track = EnsureComp<TrackUserComponent>(effectUid);
        track.User = defender.Value;

        var duration = Math.Max(0.2f, ev.Duration);
        var baseTipAngle = localAngle + melee.WideAnimationRotation;
        var side = ev.Flip ? 1f : -1f;
        var raiseRot = baseTipAngle + Angle.FromDegrees(75f * side);
        var braceRot = baseTipAngle + Angle.FromDegrees(95f * side);
        var holdRot = baseTipAngle + Angle.FromDegrees(85f * side);

        var offset = melee.AnimationOffset;
        var raiseOffset = forward * (offset * 0.65f);
        var braceOffset = forward * (offset * 0.45f);
        var holdOffset = forward * (offset * 0.55f);
        var baseColor = effectSprite.Color;

        _sprite.SetRotation((effectUid, effectSprite), raiseRot);
        _sprite.SetOffset((effectUid, effectSprite), raiseOffset);

        var guardAnim = new Animation
        {
            Length = TimeSpan.FromSeconds(duration),
            AnimationTracks =
            {
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(SpriteComponent),
                    Property = nameof(SpriteComponent.Rotation),
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(raiseRot, 0f),
                        new AnimationTrackProperty.KeyFrame(braceRot, duration * 0.12f),
                        new AnimationTrackProperty.KeyFrame(holdRot, duration * 0.16f, Easings.OutQuart),
                        new AnimationTrackProperty.KeyFrame(holdRot, duration * 0.72f),
                    },
                },
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(SpriteComponent),
                    Property = nameof(SpriteComponent.Offset),
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(raiseOffset, 0f),
                        new AnimationTrackProperty.KeyFrame(braceOffset, duration * 0.12f),
                        new AnimationTrackProperty.KeyFrame(holdOffset, duration * 0.16f, Easings.OutQuart),
                        new AnimationTrackProperty.KeyFrame(holdOffset, duration * 0.72f),
                    },
                },
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(SpriteComponent),
                    Property = nameof(SpriteComponent.Color),
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(baseColor, 0f),
                        new AnimationTrackProperty.KeyFrame(baseColor, duration * 0.72f),
                        new AnimationTrackProperty.KeyFrame(baseColor.WithAlpha(0f), duration * 0.28f),
                    },
                },
            },
        };

        _animation.Play(effectUid, guardAnim, ClashGuardAnimationKey);
    }

    private static Animation GetBraceAnimation(Vector2 backDir)
    {
        const float length = 0.18f;

        return new Animation
        {
            Length = TimeSpan.FromSeconds(length),
            AnimationTracks =
            {
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(SpriteComponent),
                    Property = nameof(SpriteComponent.Offset),
                    InterpolationMode = AnimationInterpolationMode.Linear,
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(Vector2.Zero, 0f),
                        new AnimationTrackProperty.KeyFrame(backDir * 0.10f, 0.05f),
                        new AnimationTrackProperty.KeyFrame(backDir * 0.07f, 0.05f),
                        new AnimationTrackProperty.KeyFrame(Vector2.Zero, 0.08f, Easings.OutQuart),
                    },
                },
            },
        };
    }
}
