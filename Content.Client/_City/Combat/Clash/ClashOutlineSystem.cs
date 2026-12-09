using System.Numerics;
using Content.Client.Graphics;
using Content.Shared._City.Combat.Clash;
using Content.Shared._City.Factions;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Prototypes;

namespace Content.Client._City.Combat.Clash;

/// <summary>
/// Applies colored sprite outlines to clashing and assisting characters using the built-in
/// <c>outline.swsl</c> post-shader: green for yourself, blue for allies, and red for enemies.
/// </summary>
public sealed partial class ClashOutlineSystem : EntitySystem
{
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery;

    private const string ClashOutlinePostShaderId = "city-clash-outline";
    private static readonly ProtoId<ShaderPrototype> OutlineShaderProto = "SelectionOutlineInrange";
    private const float DesiredOutlineThickness = 0.5f;
    private const float OutlineDarkenFactor = 0.55f;
    private const float OutlineAlpha = 0.45f;
    private const float NeutralOutlineAlpha = 0.35f;

    private ShaderInstance? _selfShader;
    private ShaderInstance? _allyShader;
    private ShaderInstance? _enemyShader;
    private ShaderInstance? _neutralShader;

    private readonly HashSet<EntityUid> _outlined = new();
    private readonly HashSet<EntityUid> _active = new();
    private readonly List<EntityUid> _toRemove = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ClashRollComponent, BeforePostShaderRenderEvent>(OnBeforePostShaderRender);
        SubscribeLocalEvent<ClashAssistComponent, BeforePostShaderRenderEvent>(OnBeforePostShaderRender);

        UpdatesAfter.Add(typeof(SharedEyeSystem));
    }

    public override void Shutdown()
    {
        foreach (var uid in _outlined)
        {
            if (!Deleted(uid) && _spriteQuery.TryComp(uid, out var sprite))
                _sprite.RemovePostShader((uid, sprite), ClashOutlinePostShaderId);
        }

        _outlined.Clear();
        _active.Clear();
        _toRemove.Clear();

        _selfShader?.Dispose();
        _allyShader?.Dispose();
        _enemyShader?.Dispose();
        _neutralShader?.Dispose();
        _selfShader = null;
        _allyShader = null;
        _enemyShader = null;
        _neutralShader = null;

        base.Shutdown();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        _active.Clear();

        var viewer = _player.LocalSession?.AttachedEntity;
        ClashVisualHelper.LocalClashContext? localClash = ClashVisualHelper.TryGetLocalClash(EntityManager, viewer, out var ctx)
            ? ctx
            : null;
        EntityManager.TrySystem<SharedCityFactionSystem>(out var factions);

        var rollQuery = EntityQueryEnumerator<ClashRollComponent, SpriteComponent>();
        while (rollQuery.MoveNext(out var uid, out _, out var sprite))
        {
            var rel = ClashVisualHelper.GetClashRelation(EntityManager, factions, viewer, uid, localClash);
            ApplyOutline(uid, sprite, rel);
            _active.Add(uid);
        }

        var assistQuery = EntityQueryEnumerator<ClashAssistComponent, SpriteComponent>();
        while (assistQuery.MoveNext(out var uid, out _, out var sprite))
        {
            if (_active.Contains(uid))
                continue;

            var rel = ClashVisualHelper.GetClashRelation(EntityManager, factions, viewer, uid, localClash);
            ApplyOutline(uid, sprite, rel);
            _active.Add(uid);
        }

        if (_outlined.Count == _active.Count && _outlined.SetEquals(_active))
            return;

        _toRemove.Clear();
        foreach (var uid in _outlined)
        {
            if (!_active.Contains(uid))
                _toRemove.Add(uid);
        }

        foreach (var uid in _toRemove)
        {
            RemoveOutline(uid);
        }
    }

    private void ApplyOutline(EntityUid uid, SpriteComponent sprite, ClashRelation relation)
    {
        var shader = GetShader(relation);
        if (_sprite.TryGetPostShader(sprite, ClashOutlinePostShaderId, out var entry) && entry.Shader == shader)
        {
            _outlined.Add(uid);
            return;
        }

        _sprite.SetPostShader((uid, sprite), new SpriteComponent.PostShaderArgs(ClashOutlinePostShaderId, shader)
        {
            After = ContentPostShaderIds.AfterBaseEffects,
            RaiseShaderEvent = true,
        });
        _outlined.Add(uid);
    }

    private void RemoveOutline(EntityUid uid)
    {
        if (!Deleted(uid) && _spriteQuery.TryComp(uid, out var sprite))
            _sprite.RemovePostShader((uid, sprite), ClashOutlinePostShaderId);

        _outlined.Remove(uid);
    }

    private ShaderInstance GetShader(ClashRelation relation)
    {
        return relation switch
        {
            ClashRelation.Self => _selfShader ??= CreateShader(ClashRelation.Self),
            ClashRelation.Ally => _allyShader ??= CreateShader(ClashRelation.Ally),
            ClashRelation.Enemy => _enemyShader ??= CreateShader(ClashRelation.Enemy),
            _ => _neutralShader ??= CreateShader(ClashRelation.Neutral),
        };
    }

    private ShaderInstance CreateShader(ClashRelation relation)
    {
        var shader = _prototype.Index(OutlineShaderProto).InstanceUnique();
        var baseColor = ClashVisualHelper.GetRelationColor(relation);
        var alpha = relation == ClashRelation.Neutral ? NeutralOutlineAlpha : OutlineAlpha;
        var color = new Color(
            baseColor.R * OutlineDarkenFactor,
            baseColor.G * OutlineDarkenFactor,
            baseColor.B * OutlineDarkenFactor,
            alpha);
        shader.SetParameter("outline_color", color);
        shader.SetParameter("outline_fullbright", true);
        shader.SetParameter("outline_width", DesiredOutlineThickness);
        return shader;
    }

    private void OnBeforePostShaderRender<TComp>(Entity<TComp> ent, ref BeforePostShaderRenderEvent args)
        where TComp : IComponent
    {
        if (args.Id != ClashOutlinePostShaderId)
            return;

        var zoom = args.Viewport.Eye?.Zoom ?? Vector2.Zero;
        var zoomLength = zoom.Length();
        if (zoomLength < float.Epsilon)
            return;

        args.Shader.SetParameter("outline_width", DesiredOutlineThickness * args.Viewport.RenderScale.Length() / zoomLength);
    }
}
