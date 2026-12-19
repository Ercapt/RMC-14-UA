using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared._RMC14.Entrenching;
using Content.Shared._RMC14.Standing;
using Content.Shared._RMC14.Xenonids.Rest;
using Content.Shared.Burial.Components;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Events;
using Content.Shared.Climbing.Systems;
using Content.Shared.DoAfter;
using Content.Shared.DragDrop;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics.Events;
using Robust.Shared.Prototypes;

namespace Content.Shared._Mriya.Entrenching;

public sealed class TrenchSystem : EntitySystem
{
    private static readonly EntProtoId TrenchPrototype = "MRTrench";
    private static readonly TimeSpan DigDelay = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan FillDelay = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan PrepareGrassDelay = TimeSpan.FromSeconds(6);

    private const string MattedGrassId = "CMPlanetMattedGrass";
    private const string MattedGrass2Id = "CMPlanetMattedGrass2";
    private const string MattedGrass3Id = "CMPlanetMattedGrass3";
    private const string MattedGrass4Id = "CMPlanetMattedGrass4";
    private static readonly SoundSpecifier DigSound = new SoundCollectionSpecifier("CMEntrenchingThud", AudioParams.Default.WithVolume(-3));
    private static readonly SoundSpecifier FillSound = new SoundCollectionSpecifier("CMEntrenchingRustle", AudioParams.Default.WithVolume(-6));

    private const string DirtCState = "dirt_c";
    private const string DirtNState = "dirt_n";
    private const string DirtEState = "dirt_e";
    private const string DirtWState = "dirt_w";
    private const string DirtSState = "dirt_s";
    private const string DirtEnState = "dirt_en";
    private const string DirtWnState = "dirt_wn";
    private const string DirtSeState = "dirt_se";
    private const string DirtSwState = "dirt_sw";
    private const string DirtNweState = "dirt_nwe";
    private const string DirtSenState = "dirt_sen";
    private const string DirtSweState = "dirt_swe";
    private const string DirtSwnState = "dirt_swn";
    private const string DirtWsenState = "dirt_wsen";
    private const string DirtEwState = "dirt_ew";
    private const string DirtSnState = "dirt_sn";

    private const int NorthConnection = 1;
    private const int EastConnection = 1 << 1;
    private const int SouthConnection = 1 << 2;
    private const int WestConnection = 1 << 3;
    private const int AllConnections = NorthConnection | EastConnection | SouthConnection | WestConnection;

    private static readonly Vector2i NorthOffset = new(0, 1);
    private static readonly Vector2i EastOffset = new(1, 0);
    private static readonly Vector2i SouthOffset = new(0, -1);
    private static readonly Vector2i WestOffset = new(-1, 0);

    private static readonly (Vector2i Neighbour, Vector2 Offset, Angle Rotation)[] BarrierSides =
    [
        (NorthOffset, new Vector2(0, 0.5f), Angle.Zero),
        (EastOffset, new Vector2(0.5f, 0), Angle.FromDegrees(90)),
        (SouthOffset, new Vector2(0, -0.5f), Angle.Zero),
        (WestOffset, new Vector2(-0.5f, 0), Angle.FromDegrees(90)),
    ];

    private static readonly Vector2i[] NeighbourOffsets =
    [
        NorthOffset,
        EastOffset,
        SouthOffset,
        WestOffset,
    ];

    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly ClimbSystem _climb = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedMapSystem _mapSystem = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;

    private static readonly EntProtoId TrenchBarrierPrototype = "MRTrenchBarrier";
    private readonly Dictionary<EntityUid, HashSet<EntityUid>> _barriersByTrench = [];

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<TrenchComponent, ComponentStartup>(OnTrenchStartup);
        SubscribeLocalEvent<TrenchComponent, MapInitEvent>(OnTrenchMapInit);
        SubscribeLocalEvent<TrenchComponent, InteractHandEvent>(OnTrenchInteractHand);
        SubscribeLocalEvent<TrenchComponent, TargetBeforeClimbEvent>(OnTrenchBeforeClimb);
        SubscribeLocalEvent<TrenchComponent, CanDropTargetEvent>(OnTrenchCanDrop, before: [typeof(ClimbSystem)]);
        SubscribeLocalEvent<ShovelComponent, AfterInteractEvent>(OnShovelAfterInteract, before: [typeof(BarricadeSystem)]);
        SubscribeLocalEvent<ShovelComponent, TrenchDigDoAfterEvent>(OnDigComplete);
        SubscribeLocalEvent<ShovelComponent, TrenchFillDoAfterEvent>(OnFillComplete);
        SubscribeLocalEvent<ShovelComponent, TrenchPrepareGrassDoAfterEvent>(OnPrepareGrassComplete);

        SubscribeLocalEvent<TrenchBarrierComponent, PreventCollideEvent>(OnBarrierPreventCollide);
        SubscribeLocalEvent<ClimbingComponent, StartClimbEvent>(OnStartClimb);
        SubscribeLocalEvent<ClimbingComponent, EndClimbEvent>(OnEndClimb);
    }

    private void OnTrenchStartup(Entity<TrenchComponent> trench, ref ComponentStartup args)
    {
        var xform = Transform(trench);
        if (xform.GridUid is not { } gridUid || !TryComp(gridUid, out MapGridComponent? grid))
            return;

        var indices = _mapSystem.TileIndicesFor(gridUid, grid, xform.Coordinates);
        RefreshBarrierNetwork((gridUid, grid), indices);
    }

    private void OnTrenchMapInit(Entity<TrenchComponent> trench, ref MapInitEvent args)
    {
        RefreshVisuals(trench);

        var xform = Transform(trench);
        if (xform.GridUid is not { } gridUid || !TryComp(gridUid, out MapGridComponent? grid))
            return;

        var gridEnt = new Entity<MapGridComponent>(gridUid, grid);
        var indices = _mapSystem.TileIndicesFor(gridUid, grid, xform.Coordinates);
        RefreshNeighbourVisuals(gridEnt, indices);
        RefreshBarrierNetwork(gridEnt, indices);
    }

    private void OnTrenchBeforeClimb(Entity<TrenchComponent> trench, ref TargetBeforeClimbEvent args)
    {
        if (TryGetTrenchAt(_transform.GetMoverCoordinates(args.GettingPutOnTable), out _))
            args.Cancel();
    }

    private void OnTrenchCanDrop(Entity<TrenchComponent> trench, ref CanDropTargetEvent args)
    {
        if (TryGetTrenchAt(_transform.GetMoverCoordinates(args.Dragged), out _))
        {
            args.CanDrop = false;
            args.Handled = true;
        }
    }

    private void OnTrenchInteractHand(Entity<TrenchComponent> trench, ref InteractHandEvent args)
    {
        if (args.Handled)
            return;

        if (TryGetTrenchAt(_transform.GetMoverCoordinates(args.User), out _))
            return;

        if (_climb.TryClimb(args.User, args.User, trench.Owner, out _))
            args.Handled = true;
    }

    private void OnShovelAfterInteract(Entity<ShovelComponent> tool, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach)
            return;
        if (args.Target is { } target && !HasComp<TrenchComponent>(target))
            return;

        if (!_interaction.InRangeUnobstructed(args.User, args.ClickLocation, popup: false))
            return;

        if (TryGetTrenchAt(args.ClickLocation, out var trench))
        {
            StartFilling(tool, args.User, trench.Value, args.ClickLocation);
            args.Handled = true;
            return;
        }

        if (args.Target != null)
            return;
        if (HasComp<EntrenchingToolComponent>(tool.Owner) &&
            _lookup.GetEntitiesInRange<EmptySandbagComponent>(_transform.GetMoverCoordinates(args.User), 1.5f).Count > 0)
        {
            return;
        }

        if (!CanDig(tool, args.User, args.ClickLocation))
            return;

        if (TryGetTileRef(args.ClickLocation, out var tileRef) && IsUnpreparedMattedGrass(tileRef.Value))
        {
            StartPreparingGrass(tool, args.User, args.ClickLocation);
            args.Handled = true;
            return;
        }

        StartDigging(tool, args.User, args.ClickLocation);
        args.Handled = true;
    }

    private void StartDigging(Entity<ShovelComponent> tool, EntityUid user, EntityCoordinates coordinates)
    {
        var ev = new TrenchDigDoAfterEvent(GetNetCoordinates(coordinates));
        var doAfter = new DoAfterArgs(EntityManager, user, DigDelay / Math.Max(tool.Comp.SpeedModifier, 0.01f), ev, tool, used: tool)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            BreakOnHandChange = true,
            DuplicateCondition = DuplicateConditions.SameTool | DuplicateConditions.SameTarget,
        };

        if (!_doAfter.TryStartDoAfter(doAfter))
            return;

        _popup.PopupClient(Loc.GetString("cm-entrenching-start-digging"), user, user);
        _audio.PlayPredicted(GetDigSound(tool.Owner), user, user);
    }

    private void StartPreparingGrass(Entity<ShovelComponent> tool, EntityUid user, EntityCoordinates coordinates)
    {
        var ev = new TrenchPrepareGrassDoAfterEvent(GetNetCoordinates(coordinates));
        var doAfter = new DoAfterArgs(EntityManager, user, PrepareGrassDelay / Math.Max(tool.Comp.SpeedModifier, 0.01f), ev, tool, used: tool)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            BreakOnHandChange = true,
            DuplicateCondition = DuplicateConditions.SameTool | DuplicateConditions.SameTarget,
        };

        if (!_doAfter.TryStartDoAfter(doAfter))
            return;

        _popup.PopupClient(Loc.GetString("cm-entrenching-start-digging"), user, user);
        _audio.PlayPredicted(GetDigSound(tool.Owner), user, user);
    }

    private void StartFilling(Entity<ShovelComponent> tool, EntityUid user, Entity<TrenchComponent> trench, EntityCoordinates coordinates)
    {
        var ev = new TrenchFillDoAfterEvent(GetNetCoordinates(coordinates));
        var doAfter = new DoAfterArgs(EntityManager, user, FillDelay / Math.Max(tool.Comp.SpeedModifier, 0.01f), ev, tool, target: trench, used: tool)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            BreakOnHandChange = true,
            DuplicateCondition = DuplicateConditions.SameTool | DuplicateConditions.SameTarget,
        };

        if (!_doAfter.TryStartDoAfter(doAfter))
            return;

        _popup.PopupClient(Loc.GetString("cm-entrenching-start-filling"), user, user);
        _audio.PlayPredicted(GetFillSound(tool.Owner), user, user);
    }

    private void OnDigComplete(Entity<ShovelComponent> tool, ref TrenchDigDoAfterEvent args)
    {
        if (args.Cancelled)
        {
            _popup.PopupClient(Loc.GetString("cm-entrenching-stop-digging"), args.User, args.User);
            return;
        }

        if (args.Handled)
            return;

        args.Handled = true;

        if (_net.IsClient)
            return;

        var coordinates = GetCoordinates(args.Coordinates);
        if (!CanDig(tool, args.User, coordinates))
            return;

        if (!_turf.TryGetTileRef(coordinates, out var tileRef))
            return;

        var gridUid = tileRef.Value.GridUid;
        if (!TryComp(gridUid, out MapGridComponent? grid))
            return;

        var gridEnt = new Entity<MapGridComponent>(gridUid, grid);
        var indices = tileRef.Value.GridIndices;
        var trench = SpawnAtPosition(TrenchPrototype, _turf.GetTileCenter(tileRef.Value));
        var trenchXform = Transform(trench);
        if (!trenchXform.Anchored)
            _transform.AnchorEntity((trench, trenchXform));

        if (TryComp(trench, out TrenchComponent? trenchComp))
            RefreshVisuals((trench, trenchComp));

        RefreshNeighbourVisuals(gridEnt, indices);
    }

    private void OnPrepareGrassComplete(Entity<ShovelComponent> tool, ref TrenchPrepareGrassDoAfterEvent args)
    {
        if (args.Cancelled)
        {
            _popup.PopupClient(Loc.GetString("cm-entrenching-stop-digging"), args.User, args.User);
            return;
        }

        if (args.Handled)
            return;

        args.Handled = true;

        if (_net.IsClient)
            return;

        var coordinates = GetCoordinates(args.Coordinates);
        if (!TryGetTileRef(coordinates, out var tileRef) || !IsUnpreparedMattedGrass(tileRef.Value))
            return;

        if (!TryComp(tileRef.Value.GridUid, out MapGridComponent? grid))
            return;

        var preparedGrass = _prototype.Index<ContentTileDefinition>(MattedGrass3Id);
        _mapSystem.SetTile(tileRef.Value.GridUid, grid, tileRef.Value.GridIndices,
            new Tile(preparedGrass.TileId));
    }

    private void OnFillComplete(Entity<ShovelComponent> tool, ref TrenchFillDoAfterEvent args)
    {
        if (args.Cancelled)
        {
            _popup.PopupClient(Loc.GetString("cm-entrenching-stop-digging"), args.User, args.User);
            return;
        }

        if (args.Handled)
            return;

        args.Handled = true;

        if (_net.IsClient)
            return;

        var coordinates = GetCoordinates(args.Coordinates);
        if (!_turf.TryGetTileRef(coordinates, out var tileRef))
            return;

        var gridUid = tileRef.Value.GridUid;
        if (!TryComp(gridUid, out MapGridComponent? grid))
            return;

        var gridEnt = new Entity<MapGridComponent>(gridUid, grid);
        var indices = tileRef.Value.GridIndices;

        if (TryGetTrenchAt(gridEnt, indices, out var trench))
        {
            RemoveTrenchBarriers(trench.Value.Owner);
            Del(trench.Value.Owner);
        }

        RefreshNeighbourVisuals(gridEnt, indices);
        RefreshBarrierNetwork(gridEnt, indices);
    }

    private bool TryGetTileRef(EntityCoordinates coordinates, [NotNullWhen(true)] out TileRef? tileRef)
    {
        if (_turf.TryGetTileRef(coordinates, out var result))
        {
            tileRef = result;
            return true;
        }

        tileRef = null;
        return false;
    }

    private static bool IsMattedGrass(string id)
    {
        return id is MattedGrassId or MattedGrass2Id or MattedGrass3Id or MattedGrass4Id;
    }

    private bool IsUnpreparedMattedGrass(TileRef tileRef)
    {
        var id = _turf.GetContentTileDefinition(tileRef).ID;
        return id is MattedGrassId or MattedGrass2Id;
    }

    private bool CanDig(Entity<ShovelComponent> tool, EntityUid user, EntityCoordinates coordinates)
    {
        if (!_interaction.InRangeUnobstructed(user, coordinates, popup: false))
            return false;

        if (!_turf.TryGetTileRef(coordinates, out var tileRef))
            return false;

        if (_turf.IsSpace(tileRef.Value))
            return false;

        var tileDef = _turf.GetContentTileDefinition(tileRef.Value);
        if (!IsMattedGrass(tileDef.ID) || !tileDef.CanDig || !tileDef.Sturdy)
            return false;

        if (_turf.IsTileBlocked(tileRef.Value, CollisionGroup.Impassable))
            return false;

        if (!TryComp(tileRef.Value.GridUid, out MapGridComponent? grid))
            return false;

        return !TryGetTrenchAt((tileRef.Value.GridUid, grid), tileRef.Value.GridIndices, out _);
    }
    public int GetAccuracyPenalty(EntityUid target)
    {
        if (!TryComp(target, out TransformComponent? xform))
            return 0;

        var coordinates = _transform.GetMoverCoordinates(target, xform);
        if (!_turf.TryGetTileRef(coordinates, out var tileRef))
            return 0;

        if (!TryComp(tileRef.Value.GridUid, out MapGridComponent? grid))
            return 0;

        if (!TryGetTrenchAt((tileRef.Value.GridUid, grid), tileRef.Value.GridIndices, out var trench))
            return 0;

        var penalty = trench.Value.Comp.Evasion;
        if (IsLyingDown(target))
            penalty += trench.Value.Comp.ProneEvasion;

        return penalty;
    }
    public bool IsLyingDown(EntityUid target)
    {
        if (TryComp(target, out StandingStateComponent? standing) && !standing.Standing)
            return true;

        if (TryComp(target, out RMCRestComponent? rest) && rest.Resting)
            return true;

        return HasComp<XenoRestingComponent>(target);
    }

    private void OnStartClimb(Entity<ClimbingComponent> climber, ref StartClimbEvent args)
    {
    }

    private void OnEndClimb(Entity<ClimbingComponent> climber, ref EndClimbEvent args)
    {
        RefreshTrenchOccupancy(climber.Owner);
    }

    private void RefreshTrenchOccupancy(EntityUid uid)
    {
        if (!TryComp(uid, out TransformComponent? xform))
            return;

        if (TryGetTrenchAt(_transform.GetMoverCoordinates(uid, xform), out _))
            EnsureComp<TrenchOccupantComponent>(uid);
        else
            RemComp<TrenchOccupantComponent>(uid);
    }

    private void OnBarrierPreventCollide(Entity<TrenchBarrierComponent> barrier, ref PreventCollideEvent args)
    {
        if (!TryComp(args.OtherEntity, out TransformComponent? xform))
            return;

        var mover = _transform.GetMoverCoordinates(args.OtherEntity, xform);
        var otherTileIsTrench = TryGetTrenchAt(mover, out _);

        if (TryComp(args.OtherEntity, out ClimbingComponent? climbing) && climbing.IsClimbing)
        {
            args.Cancelled = true;
            return;
        }

        if (HasComp<TrenchOccupantComponent>(args.OtherEntity))
        {
            if (!otherTileIsTrench)
                args.Cancelled = true;
            return;
        }

        if (!otherTileIsTrench)
            return;

        args.Cancelled = true;
    }

    private void RefreshBarrierNetwork(Entity<MapGridComponent> grid, Vector2i indices, EntityUid ignoredTrench = default)
    {
        if (_net.IsClient)
            return;

        foreach (var tile in new[]
                 {
                     indices,
                     indices + NorthOffset,
                     indices + EastOffset,
                     indices + SouthOffset,
                     indices + WestOffset,
                 })
        {
            if (TryGetTrenchAt(grid, tile, out var trench) && trench.Value.Owner != ignoredTrench)
                RefreshTrenchBarriers(trench.Value, grid, tile);
        }
    }

    private void RefreshTrenchBarriers(Entity<TrenchComponent> trench, Entity<MapGridComponent> grid, Vector2i indices)
    {
        RemoveTrenchBarriers(trench.Owner);

        var barriers = new HashSet<EntityUid>();
        var center = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, indices);
        foreach (var side in BarrierSides)
        {
            if (TryGetTrenchAt(grid, indices + side.Neighbour, out _))
                continue;

            var barrier = SpawnAttachedTo(TrenchBarrierPrototype, center.Offset(side.Offset), rotation: side.Rotation);
            if (TryComp(barrier, out TrenchBarrierComponent? barrierComp))
            {
                barrierComp.Trench = trench.Owner;
                barrierComp.Side = side.Neighbour;
            }

            barriers.Add(barrier);
        }

        _barriersByTrench[trench.Owner] = barriers;
    }

    private void RemoveTrenchBarriers(EntityUid trench)
    {
        if (!_barriersByTrench.Remove(trench, out var barriers))
            return;

        foreach (var barrier in barriers)
        {
            if (Exists(barrier) && !Terminating(barrier))
                Del(barrier);
        }
    }

    public bool TryGetTrench(EntityUid uid, [NotNullWhen(true)] out Entity<TrenchComponent>? trench)
    {
        trench = null;
        if (!TryComp(uid, out TransformComponent? xform))
            return false;

        return TryGetTrenchAt(xform.Coordinates, out trench);
    }

    public bool TryGetTrenchAt(EntityCoordinates coordinates, [NotNullWhen(true)] out Entity<TrenchComponent>? trench)
    {
        trench = null;
        if (!_turf.TryGetTileRef(coordinates, out var tileRef))
            return false;

        if (!TryComp(tileRef.Value.GridUid, out MapGridComponent? grid))
            return false;

        return TryGetTrenchAt((tileRef.Value.GridUid, grid), tileRef.Value.GridIndices, out trench);
    }

    private bool TryGetTrenchAt(Entity<MapGridComponent> grid, Vector2i indices, [NotNullWhen(true)] out Entity<TrenchComponent>? trench)
    {
        trench = null;

        var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, indices);
        while (anchored.MoveNext(out var uid))
        {
            if (uid is { } ent && TryComp(ent, out TrenchComponent? comp))
            {
                trench = (ent, comp);
                return true;
            }
        }

        return false;
    }

    private void RefreshVisuals(Entity<TrenchComponent> trench)
    {
        var xform = Transform(trench);
        var spriteState = DirtCState;

        if (xform.GridUid is { } gridUid && TryComp(gridUid, out MapGridComponent? grid))
        {
            var gridEnt = new Entity<MapGridComponent>(gridUid, grid);
            var indices = _mapSystem.TileIndicesFor(gridUid, grid, xform.Coordinates);
            spriteState = GetSpriteState(gridEnt, indices);
        }

        _appearance.SetData(trench.Owner, TrenchVisuals.State, spriteState);
    }

    private string GetSpriteState(Entity<MapGridComponent> grid, Vector2i indices)
    {
        var connections = 0;

        if (TryGetTrenchAt(grid, indices + NorthOffset, out _))
            connections |= NorthConnection;

        if (TryGetTrenchAt(grid, indices + EastOffset, out _))
            connections |= EastConnection;

        if (TryGetTrenchAt(grid, indices + SouthOffset, out _))
            connections |= SouthConnection;

        if (TryGetTrenchAt(grid, indices + WestOffset, out _))
            connections |= WestConnection;

        return connections switch
        {
            0 => DirtCState,
            NorthConnection => DirtNState,
            EastConnection => DirtEState,
            SouthConnection => DirtSState,
            WestConnection => DirtWState,
            NorthConnection | EastConnection => DirtEnState,
            NorthConnection | WestConnection => DirtWnState,
            SouthConnection | EastConnection => DirtSeState,
            SouthConnection | WestConnection => DirtSwState,
            NorthConnection | EastConnection | WestConnection => DirtNweState,
            NorthConnection | EastConnection | SouthConnection => DirtSenState,
            SouthConnection | WestConnection | EastConnection => DirtSweState,
            SouthConnection | WestConnection | NorthConnection => DirtSwnState,
            AllConnections => DirtWsenState,
            EastConnection | WestConnection => DirtEwState,
            NorthConnection | SouthConnection => DirtSnState,
            _ => DirtWsenState,
        };
    }

    private void RefreshNeighbourVisuals(Entity<MapGridComponent> grid, Vector2i indices)
    {
        foreach (var offset in NeighbourOffsets)
        {
            if (TryGetTrenchAt(grid, indices + offset, out var neighbour))
                RefreshVisuals(neighbour.Value);
        }
    }

    private SoundSpecifier GetDigSound(EntityUid tool)
    {
        return TryComp(tool, out EntrenchingToolComponent? entrenching) ? entrenching.DigSound : DigSound;
    }

    private SoundSpecifier GetFillSound(EntityUid tool)
    {
        return TryComp(tool, out EntrenchingToolComponent? entrenching) ? entrenching.FillSound : FillSound;
    }
}
