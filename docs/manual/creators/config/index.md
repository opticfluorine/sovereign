# Client and Server Configuration

This document describes the configuration options available in the `appsettings.json` file for both the client and server. These options are located under the `"Sovereign"` section.

:::{tip}
Any configuration option can be overridden from the command line by passing a `--key=value` argument, where `key` is the full path to the setting in `appsettings.json` with each level separated by `:`. For example, to override the address of the server to connect to, specify `--Sovereign:ConnectionOptions:Host=<hostname>` as a command line argument to the client.
:::

---

## Client Configuration Options

### ConnectionOptions
- **Host**: The IP address or hostname of the server to connect to.
- **Port**: The port number for the main server connection.
- **RestHost**: The IP address or hostname for REST API communication.
- **RestPort**: The port number for REST API communication.
- **RestTls**: A boolean indicating whether to use TLS for REST API communication.

### AutoUpdaterOptions
- **UpdateServerUrl**: The URL of the update server.
- **UpdateOnStartup**: A boolean indicating whether to check for updates on startup.
- **PromptForUpdate**: A boolean indicating whether to prompt the user before applying updates. Only relevant if `UpdateOnStartup` is true.

### AutoLoginOptions
- **Enabled**: A boolean indicating whether to automatically log in when the client starts. `Enabled` must be true for the other keys in this section to take effect.
- **Username**: The account username with which to log in.
- **Password**: The account password with which to log in. Stored in plain text, which is acceptable for the development and test environments this feature targets.
- **PlayerName**: The exact name of the player with which to enter the world.

When enabled, the client skips the automatic update check, logs into the configured account,
and enters the world as the named player without user interaction. Any failure (such as bad
credentials, an unknown player name, or a lost connection) is logged and the client exits
with status code 1. This feature is intended for development and testing.

### DisplayOptions
- **ResolutionWidth**: The width of the display resolution, in pixels.
- **ResolutionHeight**: The height of the display resolution, in pixels.
- **Fullscreen**: A boolean indicating whether to run in fullscreen mode.
- **MaxFramerate**: The maximum framerate for rendering.
- **Font**: The font file to use for rendering text.
- **BaseFontSize**: The base font size for text rendering.
- **BaseScalingHeight**: The base height for scaling the UI.

### RendererOptions
- **TileWidth**: The width of tiles in pixels.
- **RenderSearchSpacerX**: X padding to include when rendering (for e.g. offscreen shadows).
- **RenderSearchSpacerY**: Y/Z padding to include when rendering (for e.g. offscreen shadows).

### DayNightOptions
- **GlobalLightSteps**: A list of steps in the day/night global light cycle. Each step
  is an object having the following fields:
  - **SecondOfDay**: In-game second of day at which this step begins.
  - **Red**: Red component of global light for this step (0.0 to 1.0).
  - **Green**: Green component of global light for this step (0.0 to 1.0).
  - **Blue**: Blue component of global light for this step (0.0 to 1.0).
:::{tip}
The global light color for a specific second of the day can be found by linearly
interpolating the two steps around the point in time.
:::

### KeybindingsOptions
Client keyboard bindings. Each binding is specified as an SDL key name, using SDL's canonical
names: letters and digits as literal characters (`W`, `3`), function and navigation keys in
canonical form (`F7`, `Return`, `Escape`, `Space`, `Insert`, `Delete`, `Up`), and modifier
keys as `Left Ctrl`, `Right Ctrl`, `Left Shift`, or `Right Shift`. Punctuation keys use the
literal character, e.g. `` ` `` for the backquote key or `,` for the comma key. If a key name
is not recognized, the binding is disabled and a warning is logged at startup. Options
documented as accepting a list of key names activate the associated action when any key in
the list is used.

#### GlobalShortcuts
Shortcuts that apply to all client states.
- **ShowNetworkDebug**: Toggles the network debug window.
- **ShowImGuiDebugLog**: Toggles the Dear ImGui debug log window.
- **ShowImGuiDemo**: Toggles the Dear ImGui demo window.
- **ShowImGuiIdStackTool**: Toggles the Dear ImGui ID stack tool window.
- **ShowImGuiMetrics**: Toggles the Dear ImGui metrics window.
- **DebugFrame**: Toggles debug tracing of the next frame.
- **ShowResourceEditor**: Toggles the resource editor window.

#### InGameShortcuts
Shortcuts that apply while in the game.
- **ShowInventory**: Toggles the inventory GUI.
- **ShowChat**: Toggles the chat window.
- **ShowInGameMenu**: Toggles the in-game menu.
- **ShowPlayerDebug**: Toggles the player debug window.
- **ShowEntityDebug**: Toggles the entity debug window.
- **ShowRendererDebug**: Toggles the renderer debug window.
- **ShowTemplateEntityEditor**: Toggles the template entity editor window.
- **ToggleWorldEditMode**: Toggles world edit mode (admins only).

#### InGameActions
In-game player actions. Unless noted otherwise, each option is a single key name.
- **MoveUp**: Keys that move the player up (list).
- **MoveDown**: Keys that move the player down (list).
- **MoveLeft**: Keys that move the player left (list).
- **MoveRight**: Keys that move the player right (list).
- **Jump**: Jumps.
- **Interact**: Interacts with the targeted entity.
- **PickUpItem**: Picks up the item under the player.
- **Attack**: Attacks the entity in front of the player.
- **HotbarSlots**: Ordered list of keys selecting hotbar slots; the entry at index 0
  selects the first hotbar slot, and so on. The list is expected to have one entry per
  hotbar slot.
- **DropItemModifier**: Keys that, while held, cause a click on an inventory item to drop
  the item instead of selecting it (list).
- **ScrollZOffsetModifier**: Keys that, while held, cause the mouse wheel to vary the world
  editor Z offset (list).
- **ScrollPenWidthModifier**: Keys that, while held, cause the mouse wheel to vary the world
  editor pen width (list).

### DebugInterfaceOptions
Options for the client debug interface, a local IPC server for automated testing tools.
The interface is disabled by default. See the [Debug Interface](../../developers/debugging/debug-interface.md)
page for the wire protocol.
- **Enabled**: A boolean indicating whether the debug interface server is started with the client. Defaults to false.
- **Host**: The IPv4 address to bind the debug interface server to. The loopback address (127.0.0.1) is the default and is the intended security boundary for the interface.
- **Port**: The UDP port to bind the debug interface server to. Defaults to 12821.

---

## Server Configuration Options

### NetworkOptions
- **NetworkInterfaceIPv4**: The IPv4 network interface to bind to.
- **NetworkInterfaceIPv6**: The IPv6 network interface to bind to.
- **Host**: The hostname of the event server.
- **Port**: The port number for the event server.
- **RestHostname**: The hostname for the REST API server.
- **RestPort**: The port number for the REST API server.
- **PingIntervalMs**: The interval in milliseconds for sending ping messages.
- **ConnectionTimeoutMs**: The timeout in milliseconds for client connections.
- **EntitySyncBatchSize**: The batch size for entity synchronization. Larger batches have less overhead per batch but may be more likely to be dropped (especially on low-MTU networks).

### DatabaseOptions
- **DatabaseType**: The type of database to use. Currently only `Sqlite` is supported.
- **Host**: The database file path (for SQLite).
- **Port**: The port number for the database connection. Unused for SQLite.
- **Database**: The name of the database. Unused for SQLite.
- **Username**: The username for database authentication. Unused for SQLite.
- **Password**: The password for database authentication. Unused for SQLite.
- **Pooling**: A boolean indicating whether to use connection pooling.
- **PoolSizeMin**: The minimum size of the connection pool.
- **PoolSizeMax**: The maximum size of the connection pool.
- **SyncIntervalSeconds**: The interval in seconds for database synchronization.
- **CreateIfMissing**: Create the database if it does not already exist. SQLite only.

### NewPlayersOptions
- **AdminByDefault**: A boolean indicating whether new players are granted admin privileges by default. Defaults to `false`. To create the first admin, use the `Sovereign-ManageAccount` command-line tool (`Sovereign-ManageAccount <db> setadmin <account> true`) rather than enabling this option. On Windows, the installer offers to enable it as a convenience, but it applies to every new player and should be disabled again after the first admin is created.

### AccountsOptions
- **MaxFailedLoginAttempts**: The maximum number of failed login attempts before locking the account.
- **LoginDenialPeriodSeconds**: The duration in seconds for which login is denied when the account is locked.
- **MaxFailedLoginTrackingRecords**: The maximum number of usernames for which failed login attempts are tracked, or 0 for no limit. When the limit is reached, the least recently seen username is evicted. Defaults to 10000.
- **MinimumPasswordLength**: The minimum length for user passwords.
- **HandoffPeriodSeconds**: The duration in seconds for handoff operations.
- **MaxPlayers**: The maximum number of concurrently connected players. A value of 0 (the default) means no limit.

### ModerationOptions
- **DefaultMuteTimeoutMinutes**: The default duration in minutes for a new chat mute when no timeout is specified with the mute command.

### ScriptingOptions
- **ScriptDirectory**: The directory where scripts are stored.
- **MaxDirectoryDepth**: The maximum directory depth for script discovery.

### WorldOptions
- **AutoLoadWorldSegments**: A list of world segments to automatically load at startup. Each
  entry is an object with `X`, `Y`, and `Z` integer fields giving the world segment index.
  Auto-loaded segments are never unloaded from server memory.
- **EntityUnloadCheckIntervalSeconds**: How often, in seconds, the server checks for idle world
  segments whose entities should be unloaded from server memory.
- **EntityUnloadCutoffSeconds**: How long, in seconds, a world segment must have had no
  subscribed players before its entities are unloaded from server memory.

---

## Common Configuration Options (Client and Server)

### TimeOptions
:::{note}
All time-related options must match between client and server configurations in order for in-game clock
synchronization to work correctly.
:::
 - **SecondsPerHour**: Number of real-world seconds per in-game hour.
 - **HoursPerDay**: Number of in-game hours per in-game day.
 - **DaysPerWeek**: Number of in-game days per in-game week.
 - **WeeksPerMonth**: Number of in-game weeks per in-game month.
 - **MonthsPerSeason**: Number of in-game months per in-game season (one quarter of an in-game year).
 - **SyncIntervalSeconds**: Number of seconds between clock synchronization events. (Only relevant for server.)

### MovementOptions
:::{note}
Movement-related options should match between client and server.
:::
 - **RequestIntervalTicks**: Number of ticks between subsequent movement requests.
 - **MoveExpirationTicks**: Number of ticks after which movement is stopepd if no further request is received.
 - **UpdateIntervalTicks**: Number of ticks between sending subsequent movement updates.

### RadiantOptions
 - **SearchRange**: Range in world units around a queried position within which `RadiantData` field contributions are considered when evaluating `Radiant.GetValue`. Larger values scan more world segments per query.

### PerformanceOptions
 - **SystemExecutorCount**: Number of threads to use for executing systems. Set to `0` to run all systems serially on the main thread (single-threaded execution).
 - **YieldEventLoop**: Whether to periodically yield control of the event loop thread. Lowers CPU usage at the cost of increased event latency.
 - **YieldSystemLoop**: Whether to periodically yield control of each system exeuctor thread. Lowers CPU usage at the cost of increased system latency.
 - **NetworkUpdateTimeMs**: Polling interval for the network thread. Higher values reduce CPU usage at the cost of increased (effective) network latency.

### DebugOptions
- **EnableEventLogging**: A boolean indicating whether to enable event logging.
- **EventLogDirectory**: The directory where event logs are stored.

---
