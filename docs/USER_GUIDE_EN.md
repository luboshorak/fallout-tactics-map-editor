# Skynet Tactics Editor — User Guide

Created by **Skynet** · [fallout.czech-games.net](https://fallout.czech-games.net/)

## 1. What the editor does

Skynet Tactics Editor opens a Fallout Tactics `.mis` mission, decompresses its world data and renders its tiles and entities with graphics from your installed game. Its goal is to behave like a building game: browse visible pieces, drag them into the scene, move them directly and edit gameplay properties without working with binary records.

The editor is under active development. Use copies of missions and verify them in the game.

## 2. Opening a mission

Choose **Open map** and select a `.mis` file. The default GOG campaign location is usually:

```text
Fallout Tactics\core\campaigns\missions\core
```

The editor searches upward from the mission for the game's `core` directory. Tile and sprite loading continues in the background; the status bar reports progress. Localized character and item names come from the locale files in that installation, so game content may use the language installed with Fallout Tactics even though editor controls are English.

## 3. Camera and selection

- Drag with the left or right mouse button to pan.
- Hover an object to outline the exact selectable item in yellow.
- Hold **Ctrl** and click with either mouse button to select an item. Further Ctrl-clicks add or remove items from a multi-selection.
- Hold **Ctrl** and drag with either button to select an item and move the selected group.
- Hold **Shift** and drag with the left mouse button to draw a selection box around every item in an area. Use **Ctrl+Shift** to add the area to the current selection.
- With exactly one item selected, turn the wheel over it, use **Ctrl+wheel**, press **Q/E**, or use the Position nudge rotate buttons to change direction. Group rotation is deliberately disabled. Turn the wheel elsewhere to zoom toward the pointer.
- **Ctrl+C** copies the complete selection. For one item, **Ctrl+V** starts placing its copy at a chosen position. For a group, **Ctrl+V** creates and selects a copy one grid step away while preserving all relative positions; repeated pastes continue from the newest copy.
- Press **Delete** to remove every selected item in one undoable action.
- Press **Ctrl+Z** to undo and **Ctrl+Y** to redo.
- Press **Esc** to stop catalog placement or clear the selection.
- Use **Fit map** to frame the visible scene.
- Use the two rotate buttons to view the map from each of four isometric directions.

View rotation is an editing aid. The map is reprojected and direction-dependent art is selected for the chosen view, but mission coordinates are not rotated or rewritten.

## 4. Floors and layers

The **Visible height** slider hides geometry and entities above a chosen world height. This is useful for opening buildings floor by floor. The layer check boxes separately control characters and vehicles, interactive objects and items, technical guide entities, and the **Entry and exit fields** overlay. The entry marker comes from the real `SinglePlayerSpawn`; exit diamonds come from the mission's native exit tile flag.

With **Entry and exit fields** enabled, Ctrl-click a cyan entry marker and Ctrl-drag it to move the real spawn. Ctrl-click a green exit cell to select its complete connected exit field. Ctrl-drag the field onto a matching floor area, or use Position nudge to move it one grid cell. Only the native exit flags are transferred; the floor graphics stay in place. Delete removes the selected field flags without deleting its floors, and Ctrl+Z restores the operation.

Choose **Restore game view** at any time to return to the recommended full-map height, show characters, vehicles and interactive gameplay objects, and hide technical guides.

Ground and floor tiles below an entity are rendered before it. A higher floor can cover the entity as a ceiling only when its world footprint actually lies above that entity; unrelated floors elsewhere on the map cannot hide it. This prevents vehicles and characters from appearing sunk into roads while retaining multi-level occlusion.

## 5. Building catalog

The left catalog contains tile prototypes and safely cloneable positioned entities already present in the mission. Search by visible name or filter by category. Drag an entry onto the map and release it at the desired location. Structural parts use the grid appropriate to their source type. Their height comes from the real floor under the pointer; over an empty hole the nearest floor is used rather than the Visible height ceiling. Placement keeps the current zoom and camera position.

Every structural prototype preserves the real grid origin of its existing mission instances. Dragging uses grid-sized deltas instead of rounding against a global zero point, so moving a piece away and back returns it to precisely the same cell. Position nudge moves structural selections by one complete grid cell.

Some tiles have directional siblings such as NW, NE, SE and SW. Rotating a held tile selects the matching prototype when it exists. If no sibling exists, the editor leaves the tile unchanged and reports this in the status bar.

The character inventory picker scans the complete installed entity-definition library from both `core/entities` and `core/entities_0/entities`. It can safely import an item definition that is not already embedded in the current mission, including its picture, localized name and description, class data and editable `ValueBase` price.

## 6. Characters and vehicles

Ctrl-select a character or vehicle to see:

- its localized display name and description;
- level, race/type, hit points, action points and posture when present;
- equipped hand items and armour;
- backpack contents;
- AI nature, speech keys, script tag and source definition.

Vehicles also show their actual driver, gunner, passenger seats and capacity. An actor linked to one of those vehicle references is represented by the vehicle and is not drawn a second time on the map. A nearby actor with no such data link remains an independent character.

The displayed name is resolved through Fallout Tactics localization data. Raw keys such as `CORE_rec_hm09` are technical identifiers, not character names.

### Inventory editor

Choose **Add item** to open the item browser. It shows a sprite preview, localized description, category and price in **caps**. Search or filter, edit the price if required, and choose **Add to backpack**. The editor copies a real inventory object graph from the mission rather than creating an incomplete placeholder.

Select an existing inventory row to change its `ValueBase` price or remove it. Inventory operations participate in undo and redo.

### `.ent` definition editor

When a selected character references a definition available in the extracted game data, choose **Edit .ent definition…** under Behavior, speech & scripts. The window reads the actual standalone entity file and exposes safely self-describing text, integer, floating-point and Boolean ESH properties. Nested attributes and skills appear as paths such as `Attributes / Stats / strength`.

Choose **Save definition as…** to create a separate `.ent` copy. The original game definition cannot be overwritten from this dialog. Unknown payloads are preserved byte-for-byte, all enclosing ESH sizes are rebuilt, and the result is parsed again before success is reported. A standalone definition copy is a mod asset; saving it does not silently rewrite every existing actor instance in a mission.

## 7. Doors, gates and terminals

The **Lock & terminal** card appears for relevant entities.

- Doors with `Is Lockable`, `Is Locked` and `Chance to Unlock` expose those values. Their engine skill is **Lockpick**.
- A terminal represented by `ScienceSwitch` exposes `Science Difficulty`. Its engine skill is **Science**.
- A normal `Switch` terminal may be driven entirely by mission scripts and contain no native difficulty.
- Some gates and special doors contain no lock fields. The editor explains that the entity is not lockpickable instead of adding guessed bytes to its record.

Choose **Apply interaction settings** to write supported properties. These changes are stored in the entity's original ESH property bytes and survive save/reopen verification.

## 8. Saving and testing

Choose **Save a copy**. The editor writes a complete `.mis`, compresses it and immediately reloads the new file. If reloading fails, an error is shown. Unknown and unsupported sections are preserved whenever possible.

Recommended workflow:

1. keep the original mission untouched;
2. save to a new filename;
3. copy or register the mission as required by your Fallout Tactics mod setup;
4. launch the game and test navigation, triggers, doors, inventories and scripts;
5. return to the editor and iterate.

Structural verification cannot prove gameplay behavior. Triggers and scripts may depend on exact tags, references, regions or coordinates.

## 9. Troubleshooting

**Graphics are missing:** open a mission from inside a normal Fallout Tactics `core` tree, or check that `tiles_0`/`tiles_0.bos` and sprite archives exist.

**An object cannot be rotated:** the mission may not contain another directional prototype for that tile.

**A gate has no lock settings:** its original entity definition contains no native lock fields and may be controlled by scripts.

**Game content is not English:** those names and descriptions come from the locale installed with the game; editor controls remain English.

**A saved mission opens in the editor but fails in game:** restore the original and test a smaller change. Check mission-specific scripts, tags and campaign registration.

## 10. Credits and license

Skynet Tactics Editor was created by **Skynet** for [fallout.czech-games.net](https://fallout.czech-games.net/). It may be copied and modified under the repository's custom permissive attribution license, provided that the author and site link remain visible.

Fallout and Fallout Tactics are trademarks of their respective owners. Game assets are not distributed with or licensed by this editor.
