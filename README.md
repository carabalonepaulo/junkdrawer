# Junk Drawer

Adds configurable red trash slots at the end of the player's inventory, in the spirit of Terraria's
trash slot. Items placed in a trash slot are not deleted right away: they stay there until another
item is placed on top of them. Because of that, the slots double as emergency extra storage and as a
last-resort destination when picking up items with a full inventory.

## Requirements

- Vintage Story **1.23.0-pre.4** (nightly build)
- Install on both client and server (works in singleplayer and multiplayer).

## Installation

Place the `JunkDrawer-0.1.0-pre.4.zip` (or the built mod folder) in your `Mods` folder on the client
and server.

## How it works

- The trash slots are part of the normal inventory grid, always placed after every other slot
  (including slots added by equipped bags such as backpacks and mining bags). They are tinted red and
  show a centered trash can icon in the background so they stand out from normal and bag slots.
- **Putting an item in an empty trash slot** stores it; nothing is deleted.
- **Putting a different item into an occupied trash slot** destroys the item that was there and
  stores the new one. This is the only way a trash item is deleted.
- Putting a stack of the same item on top merges into the existing stack like a normal slot when
  there is room; if the stack cannot merge (for example a full stack), the previous content is
  replaced.
- **Taking items out** works like any other slot: left click takes the whole stack, right click takes
  half, mouse wheel takes one, shift-click moves the stack to another inventory.
- **Pickup overflow:** an item picked up from the ground only goes to a trash slot when the trash
  slot is empty and no other inventory slot can take it (hotbar, bag slots and character slots are
  full or cannot hold that item). Automatic placement never replaces an occupied trash slot; if the
  trash is occupied and everything else is full, the item stays on the ground.
- Trash slots are saved with the player and persist across logout/restart while `TrashSlots.PersistContents`
  is `true` (default). When it is `false`, trash contents are discarded when the player leaves the world
  and any stored trash data for that player is cleared. Their contents are not dropped on death.
- When the configured number of trash slots is reduced, items from removed slots are moved to the
  player's normal inventory; anything that does not fit is dropped at the player's feet.
- Trash slots belong to the survival inventory screen; the creative mode inventory screen is
  unchanged.

## Configuration

The server owns the configuration. Edit `ModConfig/junkdrawer.json`, use the in-game config screen
(when ConfigKit or ConfigLib is installed), or use the `/junkdrawer config` commands (requires the
`controlserver` privilege).

```json
{
  "TrashSlots": {
    "Count": 1,
    "PersistContents": true
  }
}
```

| Setting | Description | Default | Range |
| --- | --- | --- | --- |
| `TrashSlots.Count` | Number of red trash slots at the end of the inventory. `0` disables the trash slots. | `1` | `0`-`10` |
| `TrashSlots.PersistContents` | Keep the items in the trash slots across logout and world restarts. When `false`, trash contents are discarded when the player leaves the world. | `true` | `true`/`false` |

ConfigKit and ConfigLib are supported as optional config managers (ConfigLib takes precedence when
both are installed). Without them the mod uses its own `ModConfig/junkdrawer.json`.

Changes are synchronized live: online players receive the new value immediately (their inventory
updates without reconnecting), and players who join later receive the current value on login.

### Commands

```
/junkdrawer config list
/junkdrawer config get
/junkdrawer config set count <0-10>
/junkdrawer config set persist <true|false>
/junkdrawer config reload
```

Examples: `/junkdrawer config set count 3`, `/junkdrawer config set persist false`,
`/junkdrawer config set trashslots count 2`.

## Building

Set `VINTAGE_STORY` to the Vintage Story 1.22.8 installation folder and build with the .NET 10 SDK:

```powershell
$env:VINTAGE_STORY = "C:\Users\kelaia\AppData\Roaming\VSSTABLE"
dotnet build src/JunkDrawer/JunkDrawer.csproj -c Release
dotnet test tests/JunkDrawer.Tests/JunkDrawer.Tests.csproj -c Release
```

The mod output is written to `src/JunkDrawer/bin/Release/Mods/mod`.

## Project layout

```
src/JunkDrawer/                 mod project (net10.0, references the 1.22.8 game assemblies)
  modicon.png                   mod logo (512x512, icon centered on the solid dark background)
  JunkDrawerConfig.cs           nested config (fallback JSON, ConfigKit) and flat config (ConfigLib)
  ConfigBackend.cs              reflection adapter for ConfigKit / ConfigLib + fallback JSON
  JunkDrawerModSystem*.cs       config sync, commands, server/client glue
  TrashSlot.cs                  ItemSlotTrash slot behavior
  TrashState.cs                 per-inventory trash slot storage and persistence helpers
  JunkDrawerPatches.cs          Harmony patches that splice the slots into the player inventory
tests/JunkDrawer.Tests/         config unit tests
```

## License

MIT. See [LICENSE](LICENSE).
