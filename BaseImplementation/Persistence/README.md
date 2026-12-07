# GameFrameworkBaseImplementation — World Persistence & Serialization

This assembly provides the shared, networking-agnostic persistence layer (`Persistence/`) built on **MemoryPack** and `IComponentsContainer`.

## Core Principles

1. **Save == Late-Join State**
   Any state restored by an `ISerializedObject` on the server must be written into replicated state (`NetworkVariable` / `NetworkList`). Netcode automatically propagates that state to connected clients and future late joiners — no custom save-sync RPCs are required.

2. **Component Responsibility Contract**
   - An `ISerializedObject` placed on an entity component is responsible **solely for its own component's state on that entity** — never for sibling components or other entities.
   - The owning entity (`AbstractActor` or `NetworkedGameMode`) acts as the root `ISerializedObject`, aggregating every sibling `ISerializedObject` from its `ComponentsContainer` in **O(1)** via `EntityStateSerializer` (excluding itself).
   - **Multiple sibling components of the same type** are supported (up to **16 instances** per type on a single entity) via a 32-bit composite key `(TypeHash << 4) | (InstanceIndex & 0x0F)`. Note that `InstanceIndex` follows the component registration order in the prefab hierarchy — avoid reordering or removing a middle instance of the same type without migrating existing saves.
   - Entity identity (`UUID`, `ResourcePath`, `Position`, `Rotation`) is stored on `ActorSnapshot` rather than in a separate transform component.

3. **Single-Owner Cross-Entity Relations & Two-Pass Restore**
   - Relations between two entities are saved on **one side only** — the side holding the authoritative replicated reference (e.g. held item → holder, socket → stacked items, vehicle seat → occupant, controller → possessed pawn).
   - References are stored as **UUID strings** (never ephemeral `NetworkObjectReference`).
   - Restore runs in two passes after spawning all dynamic actors and waiting one frame for `Start()` / `InjectEntityDependencies()`:
     - **Pass 1 (`ISerializedObject.Deserialize(data, version)`)**: restores local state and caches pending UUIDs.
     - **Pass 2 (`ISerializedObjectLinker.ResolveReferences(registry)`)**: resolves cached UUIDs via `IIDRegistry` and re-applies relations through the regular server gameplay API. Unresolved UUIDs (e.g. an offline player) must degrade gracefully.

4. **UUID Restoration**
   - During a restore, every actor's `UUID` is reset to its saved/initial state:
     - Dynamically spawned actors receive their saved `UUID` before `NetworkObject.Spawn` (`Server_PrepareUuid`).
     - Scene-placed actors have their `UUID` restored to their saved deterministic UUID (`TryToChangeUUID`).

5. **Owner-Authoritative NetworkTransform**
   - `NetworkTransform` remains owner-authoritative. When the server teleports a pawn owned by a remote client, `NetworkedPawn.Teleport` delegates execution to the owning client via a targeted RPC so the owner commits the teleport locally (PhysX + `NetworkTransform.Teleport`) without fighting authority.

6. **Player Persistence**
   - Players are keyed by a stable `PlayerKey` (never by ephemeral `ClientId`).
   - Connected players keep their existing `Controller` (preserving connection and input device binding); their controller state is deserialized and their body pawn is respawned/teleported.
   - Offline players are kept in `_pendingPlayers` until they reconnect, at which point `Server_SpawnPlayer` restores their saved controller and body.

## Binary File Format (`SnapshotFile`)

```text
[4 bytes magic "SOSV"] [2 bytes ushort FormatVersion] [1 byte flags (bit0 = Deflate)] [MemoryPack WorldSnapshot]
```

- Writes are atomic (`slot.sav.tmp` → `File.Replace` → `slot.sav` + `slot.sav.bak`) on a background thread.
- Saved under `Application.persistentDataPath/Saves/{slot}.sav`.

## Schema Evolution & Migrations

| Change | Scope | How it is handled |
|---|---|---|
| Add a new saveable component | Component | Missing key in old save → component keeps default values |
| Remove a saveable component | Component | Unknown key in old save → silently ignored |
| Rename a class or move namespace | Component | Annotate with `[SerializedTypeId("stable-id")]` **before** renaming |
| Add/remove fields on a class DTO | Field | `[MemoryPackable(GenerateType.VersionTolerant)]` + `[MemoryPackOrder(n)]` (never reuse deleted order numbers) |
| Change an `unmanaged` struct (e.g. `NetworkedComponent<TState>`) | Field | Unmanaged structs are **not** version-tolerant in MemoryPack — increment `SerializationVersion` and override `Deserialize(byte[] data, ushort version)` |
| Move or rename a prefab in `Resources/` | Actor | Add an entry to `ResourcePathRedirectMap` |
| Delete a prefab | Actor | Logged as a warning and skipped |
| Breaking root `WorldSnapshot` change | File | Increment `SnapshotFile.CurrentFormatVersion` and register an `ISnapshotMigration` |
