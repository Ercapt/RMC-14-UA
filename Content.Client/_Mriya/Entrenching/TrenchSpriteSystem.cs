using System.Numerics;
using Content.Shared._Mriya.Entrenching;
using Content.Shared.Climbing.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.ContentPack;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations;
using Robust.Shared.Utility;
using RobustVector4 = Robust.Shared.Maths.Vector4;

namespace Content.Client._Mriya.Entrenching;

public sealed class TrenchSpriteSystem : EntitySystem
{
    private static readonly ProtoId<ShaderPrototype> TrenchCutShader = "MRTrenchCut";
    private static readonly ResPath MaskPath = SpriteSpecifierSerializer.TextureRoot / new ResPath("_Mriya/Structures/Misc/Trenches/mask.rsi");
    private static readonly HashSet<string> MaskDownStates =
    [
        "dirt_c",
        "dirt_n",
        "dirt_e",
        "dirt_w",
        "dirt_en",
        "dirt_wn",
        "dirt_nwe",
        "dirt_ew",
    ];

    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly IResourceCache _resourceCache = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly TrenchSystem _trench = default!;

    private readonly Dictionary<EntityUid, ShaderInstance> _shaders = new();
    private readonly HashSet<EntityUid> _maskedSprites = [];
    private readonly HashSet<EntityUid> _seenSprites = [];
    private readonly List<EntityUid> _cleanup = [];
    private Texture? _maskDown;
    private RobustVector4 _maskUvRect;

    public override void Initialize()
    {
        base.Initialize();

        if (!_resourceCache.TryGetResource(MaskPath, out RSIResource? resource) ||
            !resource.RSI.TryGetState("mask_down", out var state))
        {
            return;
        }

        if (state.Frame0 is AtlasTexture atlas)
        {
            _maskDown = atlas.SourceTexture;
            _maskUvRect = new RobustVector4(
                atlas.SubRegion.Left / atlas.SourceTexture.Width,
                1f - atlas.SubRegion.Bottom / atlas.SourceTexture.Height,
                atlas.SubRegion.Width / atlas.SourceTexture.Width,
                atlas.SubRegion.Height / atlas.SourceTexture.Height);
        }
        else
        {
            _maskDown = state.Frame0;
            _maskUvRect = new RobustVector4(0f, 0f, 1f, 1f);
        }
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        _seenSprites.Clear();
        var query = EntityQueryEnumerator<ClimbingComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out _, out var sprite))
        {
            _seenSprites.Add(uid);
            if (_maskDown != null && !_trench.IsLyingDown(uid) && TryGetTrenchMaskOrigin(uid, out var state, out var origin, out var rotation))
            {
                if (MaskDownStates.Contains(state))
                {
                    ApplyMask(uid, sprite, origin, rotation);
                    continue;
                }
            }

            ClearMask(uid, sprite);
        }

        _cleanup.Clear();
        foreach (var uid in _maskedSprites)
        {
            if (!_seenSprites.Contains(uid))
                _cleanup.Add(uid);
        }

        foreach (var uid in _cleanup)
            ClearMask(uid, null);
    }

    private bool TryGetTrenchMaskOrigin(EntityUid uid, out string state, out Vector2 origin, out float rotation)
    {
        state = string.Empty;
        origin = default;
        rotation = 0f;

        var coordinates = _transform.GetMoverCoordinates(uid);
        if (!_trench.TryGetTrenchAt(coordinates, out var trench))
            return false;

        if (!_appearance.TryGetData(trench.Value.Owner, TrenchVisuals.State, out state))
            return false;

        var trenchXform = Transform(trench.Value.Owner);
        if (trenchXform.GridUid is not { } gridUid || !TryComp(gridUid, out MapGridComponent? grid))
            return false;

        var indices = _map.TileIndicesFor(gridUid, grid, trenchXform.Coordinates);
        var tileCenter = _map.GridTileToLocal(gridUid, grid, indices).Position;
        var position = _map.WorldToLocal(gridUid, grid, _transform.ToMapCoordinates(coordinates).Position);
        origin = position - tileCenter;

        if (!TryComp(uid, out SpriteComponent? sprite))
            return false;

        rotation = sprite.NoRotation
            ? 0f
            : (float) (_transform.GetWorldRotation(uid) - _transform.GetWorldRotation(gridUid)).Theta;
        return true;
    }

    private void ApplyMask(EntityUid uid, SpriteComponent sprite, Vector2 trenchOrigin, float trenchRotation)
    {
        if (sprite.PostShader != null && (!_shaders.TryGetValue(uid, out var current) || sprite.PostShader != current))
            return;

        if (!_shaders.TryGetValue(uid, out var shader))
        {
            shader = _prototypes.Index(TrenchCutShader).InstanceUnique();
            _shaders.Add(uid, shader);
        }

        var bounds = _sprite.GetLocalBounds((uid, sprite));
        var shaderOrigin = trenchOrigin + sprite.Offset;
        shader.SetParameter("occlusion_mask", _maskDown!);
        shader.SetParameter("occlusion_mask_uv_rect", _maskUvRect);
        shader.SetParameter("trench_origin", shaderOrigin);
        shader.SetParameter("sprite_min", bounds.BottomLeft);
        shader.SetParameter("sprite_size", bounds.Size);
        shader.SetParameter("sprite_rotation", trenchRotation);

        sprite.PostShader = shader;
        _maskedSprites.Add(uid);
    }

    private void ClearMask(EntityUid uid, SpriteComponent? sprite)
    {
        if (!_maskedSprites.Remove(uid))
            return;

        if (sprite == null && !TryComp(uid, out sprite))
            return;

        if (_shaders.TryGetValue(uid, out var shader) && sprite.PostShader == shader)
            sprite.PostShader = null;
    }
}
