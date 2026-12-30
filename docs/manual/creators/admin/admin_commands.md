# Admin Chat Commands

Players with the Admin role have access to a number of administrative chat commands
for server and world management. This section describes the available admin
commands.

## Role Management

### /addadmin

**Usage:** `/addadmin [player_name]`

**Parameters:**
* `player_name`: Name of the player to be granted admin privileges.

Grants the Admin role to the given player. If the player already has the Admin role,
no change will be made.

### /removeadmin

**Usage:** `/removeadmin [player_name]`

**Parameters:**
* `player_name`: Name of the player to have admin privileges revoked.

Revokes the Admin role from the given player. If the player does not already have the
Admin role, no change will be made. This command cannot be used to revoke the Admin
role from yourself.

## Bans

Admins may ban accounts, preventing them from logging in to the server. Bans are
recorded at the account level: once an account is banned, no player character of that
account may log in. Banning a player who is currently online immediately disconnects
that player.

### /ban

**Usage:** `/ban [player_name][,duration_in_days]`

Arguments are comma-separated. Player names may contain spaces; any surrounding
whitespace on each argument is ignored.

**Parameters:**
* `player_name`: Name of the player whose account is to be banned.
* `duration_in_days`: Optional duration of the ban in days. If omitted, the ban is
  permanent.

Bans the account of the given player. If the player is currently online, the player
will be disconnected immediately. Timed bans expire automatically once their duration
has elapsed; expired bans are removed from the list of active bans when it is next
queried.

### /unban

**Usage:** `/unban [player_name]`

**Parameters:**
* `player_name`: Name of the player whose account is to be unbanned.

Lifts all active bans on the account of the given player. If the account has no active
bans, no change will be made.

### /listbans

**Usage:** `/listbans`

Lists all active bans, including the banned account, the player name used when the ban
was created, the ban duration, and the admin who created the ban.

### /addmoderator

**Usage:** `/addmoderator [player_name]`

**Parameters:**
* `player_name`: Name of the player to be granted moderator privileges.

Grants the Moderator role to the given player. If the player already has the Moderator
role, no change will be made. The player must be logged in to be granted the role;
moderator privileges are persisted to the database and will be restored when the
player logs in.

### /removemoderator

**Usage:** `/removemoderator [player_name]`

**Parameters:**
* `player_name`: Name of the player to have moderator privileges revoked.

Revokes the Moderator role from the given player. If the player does not already have
the Moderator role, no change will be made.

(moderation-commands)=
## Moderation

Players with the Moderator role (including admins) have access to a number of chat
commands for moderating player chat. Timed mutes are held in memory only and are
cleared when the server restarts. Mutes expire automatically, and mute changes are
announced to all players by the default `Sovereign/Chat/Moderation` script.

### /muteglobal

**Usage:** `/muteglobal [player_name] [timeout]`

**Parameters:**
* `player_name`: Name of the player to be muted from global chat.
* `timeout`: Optional mute duration in minutes. Defaults to the
  `DefaultMuteTimeoutMinutes` server option (5 minutes by default).

Mutes the given player from global chat for the given duration. The player must be
logged in. Muting an already-muted player replaces the mute with a new one.

### /unmuteglobal

**Usage:** `/unmuteglobal [player_name]`

**Parameters:**
* `player_name`: Name of the player to have their global chat mute removed.

Removes the global chat mute from the given player.

### /mute

**Usage:** `/mute [player_name] [timeout]`

**Parameters:**
* `player_name`: Name of the player to be muted from all chat.
* `timeout`: Optional mute duration in minutes. Defaults to the
  `DefaultMuteTimeoutMinutes` server option (5 minutes by default).

Mutes the given player from all chat (both local and global chat) for the given
duration. The player must be logged in. Muting an already-muted player replaces the
mute with a new one.

### /unmute

**Usage:** `/unmute [player_name]`

**Parameters:**
* `player_name`: Name of the player to have their all-chat mute removed.

Removes the all-chat mute from the given player.

### /listmutes

**Usage:** `/listmutes`

Lists all active mutes, including the affected player, the mute scope, and the
remaining time until each mute expires.

(chat-admin-scripting)=
## Scripting

### /listscripts

**Usage:** `/listscripts`

Lists all currently loaded scripts.

### /loadnewscripts

**Usage:** `/loadnewscripts`

Loads any scripts that are not currently loaded, but does not reload any currently
loaded scripts. Useful for when new scripts need to be loaded but you don't want to
reset the state of currently running scripts.

### /reloadscript

**Usage:** `/reloadscript [script_name]`

**Parameters:**
* `script_name`: Name of the script to reload.

Reloads the specified script.

### /reloadscripts

**Usage:** `/reloadallscripts`

Reloads all scripts, including any scripts which are not currently loaded.

### /reloadentity

**Usage:** `/reloadentity [entity_id]`

**Parameters:**
* `entity_id`: The hex-encoded entity ID of the entity to reload. If the ID is given with
  no more than 12 hex digits, it is interpreted as an offset from the first persisted entity
  ID `7fff000000000000` (e.g. `0` for entity ID `7fff000000000000`). Longer values are
  interpreted as absolute entity IDs.

Soft-reloads the given entity without unloading it. The entity's `OnEntityUnloaded` callback
is invoked, followed by its `OnEntityLoaded` callback. The entity remains in memory, no
entity unload or load events are fired, and the `OnEntityAdded`/`OnEntityRemoved` callbacks
are not called. Only entities that are currently loaded can be reloaded; template entities
and block entities are not eligible.

### /reloadtemplate

**Usage:** `/reloadtemplate [template_rel_id]`

**Parameters:**
* `template_rel_id`: The relative entity ID of the template entity (e.g. `0` for entity ID
  `7ffe000000000000`), given as a decimal integer.

Soft-reloads all currently loaded entities that have the given template. As with
`/reloadentity`, each affected entity's `OnEntityUnloaded` callback is invoked followed by
its `OnEntityLoaded` callback, and the entities remain in memory. The template entity itself
is not reloaded, since template entities do not receive entity lifecycle callbacks. Callback
hooks defined on the template entity are used for entities that do not define their own.

(chat-admin-key-value-data)=
## Key-Value Data

The key-value data stores described in the [Data Module](../scripting/api/data.md)
can also be inspected and modified with the following admin commands. These
commands follow the same rules as the scripting API: keys beginning with two
underscores (`__`) are reserved for internal use by the engine and are
read-only, and entity key-value stores are only available for loaded
non-block entities that are not template entities.

### /getvalue

**Usage:** `/getvalue key`

**Parameters:**
* `key`: Key to look up in the global key-value store.

Prints the type and value of the given key-value pair from the global key-value
store, or an error message if the key does not exist. The output is the type tag
followed by the canonical text form of the value.

### /setvalue

**Usage:** `/setvalue key [value [type]]`

**Parameters:**
* `key`: Key of the global key-value pair to be modified or removed.
* `value`: New value for the key. If omitted, the key is deleted.
* `type`: Optional type tag for the value (`String`, `Int`, `Bool`, `Float`,
  `Vector3`, or `EntityId`, case insensitive). Defaults to `String`.

Sets the value of the given key-value pair in the global key-value store, creating
the key if it does not already exist. The value is validated against the type
before it is written; an invalid value or an unknown type name reports the usage
line and does not write. If the value is omitted, the key is deleted from the
global key-value store. `Vector3` values use three comma-separated components
(for example `1,2,3`).

### /getentityvalue

**Usage:** `/getentityvalue entity_id key`

**Parameters:**
* `entity_id`: The hex-encoded entity ID of the entity, using the same convention as
  `/reloadentity`.
* `key`: Key to look up in the entity's key-value store.

Prints the type and value of the given key-value pair from the given entity's
key-value store. If the entity does not define the key itself but its template
entity does, the inherited value is printed along with a note identifying the
template entity from which it is inherited.

### /setentityvalue

**Usage:** `/setentityvalue entity_id key [value [type]]`

**Parameters:**
* `entity_id`: The hex-encoded entity ID of the entity, using the same convention as
  `/reloadentity`.
* `key`: Key of the entity key-value pair to be modified or removed.
* `value`: New value for the key. If omitted, the key is deleted.
* `type`: Optional type tag for the value (`String`, `Int`, `Bool`, `Float`,
  `Vector3`, or `EntityId`, case insensitive). Defaults to `String`.

Sets the value of the given key-value pair on the given entity, creating the key if
it does not already exist. The value is validated against the type before it is
written; an invalid value or an unknown type name reports the usage line and does
not write. The value is always written to the entity itself and never
to its template entity. If the value is omitted, the key is deleted from the entity;
if the entity's template entity defines the same key, the template's value will then
be inherited again.

## World Editing

### /addblock

**Usage:** `/addblock x y z (template_rel_id | template_name)`

**Parameters:**
* `x`: X coordinate of the new block.
* `y`: Y coordinate of the new block.
* `z`: Z coordinate of the new block.
* `template_rel_id`: The relative entity ID of the block template entity to use for
  the new block (e.g. `0` for entity ID `7ffe000000000000`).
* `template_name`: The name of the block template entity to use for the new block
  (case insensitive).

Adds a new block at the given position. If there is already a block at the given
position, no change will be made. The block template entity for the new block may
be specified by its entity ID or its name.

:::{note}
Since block template entity names are not unique, there may be conflicts when
adding a block by name. If the block has an unexpected type, remove it and add it
again using its entity ID instead of its name.
:::

### /removeblock

**Usage:** `/removeblock x y z`


**Parameters:**
* `x`: X coordinate of the block to be removed.
* `y`: Y coordinate of the block to be removed.
* `z`: Z coordinate of the block to be removed.

Removes the block at the given position. If there is not a block at the given
position, no change will be made.

:::{warning}
This action cannot be undone. If there are any child entities attached to the
removed block, they will be permanently lost.
:::

## Teleportation

### /teleport

**Usage:** `/teleport x y z`

**Parameters:**
* `x`: X coordinate of the destination world position.
* `y`: Y coordinate of the destination world position.
* `z`: Z coordinate of the destination world position.

Teleports yourself to the given world position. The coordinates must be finite
decimal numbers given in world units.

:::{note}
The destination does not need to be empty. If the destination is occupied, e.g.
inside terrain or another entity, the physics engine will resolve the overlap on
the next simulation tick.
:::

### /teleportto

**Usage:** `/teleportto player_name`

**Parameters:**
* `player_name`: Name of the player to teleport to (case insensitive).

Teleports yourself to the current position of the given player. The target player
must be logged in. As with `/teleport`, the destination may be occupied; the
physics engine will resolve any overlap on the next simulation tick.

## World Management

### /gcworld

**Usage:** `/gcworld`

Forces the unloading of the entities of all loaded world segments which have no
subscribed players and are not configured to load automatically, even if they have
not yet reached the configured unload cutoff. Unloading a world segment frees the
memory used by its blocks and other entities; the world segment is reloaded from
the database the next time a player subscribes to it.

:::{note}
World segments with unsaved block changes are skipped until the next database
synchronization, at which point a subsequent `/gcworld` will unload them. REST
requests for block data of an unloaded world segment return empty data until the
segment is reloaded.
:::

## World Segment Key-Value Data

The per-segment key-value store described in the [Data Module](../scripting/api/data.md)
can be inspected and modified with the `/segvalue` command. As with the other key-value
stores, keys beginning with two underscores (`__`) are reserved for internal use by the
engine and are read-only. Only a single world segment may be targeted per command.

### /segvalue

**Usage:** `/segvalue get|set|clear <x> <y> <z> <key> [value [type]]`

**Parameters:**
* `get|set|clear`: Whether to read, write, or remove the pair.
* `x`, `y`, `z`: Integer indices of the world segment.
* `key`: Key to read, write, or remove.
* `value`: New value for the key. Required for `set`.
* `type`: Optional type tag for the value (`String`, `Int`, `Bool`, `Float`,
  `Vector3`, or `EntityId`, case insensitive). Defaults to `String`.

Reads, writes, or removes a single key-value pair on the given world segment. `get`
prints the type tag followed by the canonical text form of the value, or reports that
the key is not set. For `set`, the value is validated against the type before it is
written; an invalid value or an unknown type name reports the usage line and does not
write. `Vector3` values use three comma-separated components (for example `1,2,3`).

**Examples:**

`/segvalue get 0 0 0 Owner` prints the owner stored for segment `(0, 0, 0)`.

`/segvalue set 0 0 0 Owner 7ffe000000000001 EntityId` sets the owner of segment
`(0, 0, 0)`.

`/segvalue clear 0 0 0 Owner` removes the owner of segment `(0, 0, 0)`.

## World Segment Flags

World segment flags are bitwise properties attached to a world segment (a 32x32x32
block region) that alter gameplay within it. Flags are used by the engine's
gameplay systems at their point of use; the currently available flag is:

* `Pvp`: allows player-initiated damage between players within the segment. The
  flag must be present on **both** the attacker's segment and the target's segment;
  if either segment lacks the flag, player-versus-player damage is refused. NPC
  attacks, environmental damage, and scripted damage are unaffected.

### /segflag

**Usage:** `/segflag add|remove <range> <flag>` or `/segflag list [range]`

**Parameters:**
* `add|remove`: Whether to set or clear the flag over the range.
* `range`: The affected world segment box, given in one of the following forms:
  * `x1 y1 [z1] x2 y2 [z2]`: a box of world segment coordinates. The four-argument
    form defines an x/y box that applies to all z; the six-argument form defines a
    full 3D box. Corners are normalized, so the two corners may be given in any order.
  * `here`: the sender's current world segment.
* `flag`: Name of the flag to add or remove (case insensitive). The `/segflag list`
  subcommand takes no flag.

Adds or removes a flag over the given box of world segments, or lists the flags
currently set within the box. Flags take effect immediately and are written to the
database at the next server synchronization.

Boxes affecting more than 65,536 segments are rejected to guard against mistyped
coordinates spanning the entire z range.

**Examples:**

`/segflag add here Pvp` enables PvP in the segment you are standing in.

`/segflag add 4 10 9 12 Pvp` enables PvP in the x/y box from segment (4, 10) to
(9, 12) across all z.

`/segflag add 4 10 2 9 12 5 Pvp` enables PvP in the 3D box from segment (4, 10, 2)
to (9, 12, 5).

`/segflag remove 4 10 9 12 Pvp` disables PvP in that same x/y box.

`/segflag list here` lists the flags set in your current segment.

`/segflag list 4 10 2 9 12 5` lists the flagged segments within the given 3D box.

## World Generation

World generation plans a region of the world from a seed and a worldgen profile,
stages it out of the world, and writes it to the world when committed. A world is
either a **single-tile world** (one profile footprint) or a **tiled world** (a world
extent made of several tiles, all sharing one seed, each tile planned with its own
profile).

A tiled world is staged in two steps: first start a tiled plan with the seed and the
world size, then add tiles at origins relative to the tiled world's origin. All tiles
of one world share the seed, so terrain, climate, and (by default) the edge margin
line up across interior seams; land can cross a seam continuously. Add `--seam-margin`
to the tiled plan to apply the edge margin at every tile's own edges instead, which
puts an ocean channel along the seams. Tiles must not overlap and must lie inside the
world extent; a tile added at the origin of an already placed tile replaces that tile
(its old staging is discarded only once the new tile has planned successfully). The
committed tiled world is stored in the world registry as one record with its per-tile
breakdown, and commit requires the staged tiles to partition the world rectangle
exactly (no gaps, no overlaps).

### /worldgen plan

**Usage:** `/worldgen plan <seed> [--profile <name>] [--at <x>,<y>]` or
`/worldgen plan <seed> --world-size <w>,<h> [--at <x>,<y>] [--seam-margin]`

**Parameters:**
* `seed`: World generation seed.
* `--profile <name>`: Profile to plan with (default `default`). Not allowed on the
  tiled form; profiles are chosen per tile.
* `--at <x>,<y>`: World origin of the footprint (single-tile form) or of the tiled
  world (tiled form); defaults to `(0, 0)`.
* `--world-size <w>,<h>`: Declares a tiled world `w` by `h` blocks. Stages the tiled
  plan shell and waits for `/worldgen tile add`; no generation runs yet.
* `--seam-margin`: Tiled form only. Applies the edge margin at every tile's own edges,
  interior seams included, so each tile keeps its own ocean frame.

The single-tile form runs the plan on a background task, loading and validating the
profile first, and replies with plan statistics and the preview path when done; use
`/worldgen status` for progress and `/worldgen abort` to cancel. The tiled form
replies with the staged seed and world extent and expects tiles to be added next.

### /worldgen tile add

**Usage:** `/worldgen tile add [--profile <name>] --at <x>,<y>`

**Parameters:**
* `--profile <name>`: Profile for the tile (default `default`). Tile footprints come
  from the profile's dimensions; profiles of different sizes may be mixed in one
  world as long as the tiles fit and do not overlap.
* `--at <x>,<y>`: Tile origin relative to the tiled world's origin.

Plans one tile of the staged tiled plan. The tile footprint must fit inside the world
extent and must not overlap any placed tile; an add overlapping a placed tile is
refused with the overlapping region named (remove the placed tile first with
`/worldgen tile remove`). An add at the exact origin of a placed tile replaces that
tile. The tile is planned in the background like a single-tile plan; on completion it
joins the staged tiled plan and the reply reports the tile statistics and preview
path.

### /worldgen tile list

**Usage:** `/worldgen tile list`

Lists the staged tiled plan: seed, world extent and origin, seam margin state, every
placed tile with its profile, size, origin and land fraction, and the world coverage
percentage (complete, or the count of uncovered rectangles).

### /worldgen tile remove

**Usage:** `/worldgen tile remove --at <x>,<y>`

Removes the placed tile at the given origin from the staged tiled plan and deletes
its staging directory. Refused when no tile is placed at that origin.

### /worldgen status

**Usage:** `/worldgen status`

Reports the current job status and progress message for the single world generation
job slot, or `Idle` when nothing is running.

### /worldgen preview

**Usage:** `/worldgen preview`

Re-reports the preview path(s) of the staged plan: the last completed single-tile
plan's preview, or every placed tile's preview for a staged tiled plan.

### /worldgen commit

**Usage:** `/worldgen commit [seed] [--force]`

**Parameters:**
* `seed`: Optional seed confirmation; refused if it does not match the staged plan.
* `--force`: Proceed even if players are subscribed to segments inside the footprint.

Commits the staged plan to the world. Segments and decorations are written in
batched, idempotent transactions, so an interrupted commit can be re-run. For a
staged tiled plan the whole world is committed as one unit: every tile must be
placed and the tiles must cover the world rectangle exactly (no gaps and no
overlaps); otherwise the commit is refused and the uncovered rectangles are listed.
Committing over a registered world that the footprint fully contains requires
`/worldgen replace`.

### /worldgen replace

**Usage:** `/worldgen replace <stagedSeed> <oldSeed> [--force]`

**Parameters:**
* `stagedSeed`: Seed of the staged plan (single-tile or tiled).
* `oldSeed`: Seed of the registered world to replace.
* `--force`: Proceed even if players are subscribed to segments inside the footprint.

Replaces a registered world whose footprint is fully contained by the staged plan's
footprint, deleting the replaced world's segments and decorations before writing the
staged plan.

### /worldgen abort

**Usage:** `/worldgen abort`

Requests cooperative cancellation of the running plan or commit job; the job stops at
its next stage or batch boundary and returns the job slot to idle. A cancelled tile
plan does not join the staged tiled plan; a cancelled commit can be re-run because the
batched writes are idempotent.
