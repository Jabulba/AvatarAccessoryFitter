# Advanced guide

Most necklaces only need the steps in the [README](../README.md). This page explains the **Advanced** section of the Necklace Fitter window, for the times when the tool needs your help or you want full control.

## Tell the pieces apart

**Advanced → Necklace pieces** lists every separate part of the necklace and its role. If the tool cannot work out the roles, the same list appears at the top of the window under **This necklace needs a hand**.

| Role | Meaning |
| --- | --- |
| **Cord** | The one bendable strand. |
| **Clasp** | A rigid fastener. It moves with the cord and keeps its shape. |
| **Pendant** | The rigid ornament with its hanging loop. |
| **Ignore** | Anything that should stay as it is. |

Click a piece in the Scene view or in the list, then set its role. To change several at once, hold **Ctrl** to add pieces one by one, or **Shift** in the list to take a whole range. Double-click a piece in the list to see it up close. There can be only one **Cord** and one **Clasp**. A **Pendant** can have several pieces if they belong to the same mesh. If the clasp is welded to the cord, separate them in Blender first.

## Trace the cord yourself

The tool follows the middle of the cord from the front, over both shoulders, to the back. **Advanced → Cord path** lets you correct that line.

1. Keep **Follow detected cord** ticked if you can. It follows the real bends between your marks.
2. Use **Move Front**, **Move Back**, **Move Left Shoulder** or **Move Right Shoulder** for a mark in the wrong place. Click near the cord in the Scene view, put the handle in the middle of the tube and press **Place point**.
3. If the line still leaves the cord, press **Add guide** and place an extra point there.

**Restore suggested path** goes back to what the tool found. **Clear marks and guides** starts over. Undo works for both.

The cord must be a single tube. It can be a closed loop, or have two ends that meet at the clasp or pendant.

## Choose exactly what the necklace rests on

**Rests on** is enough for most clothing, and **Let Fur Clip Through** for most fur. Fur that is joined to the body without a gap cannot be chosen separately. **Advanced → Fitting surfaces** gives finer control:

- **Add selected surface meshes** adds whatever you have selected in the Hierarchy. Use this for an avatar without a humanoid rig.
- Open a mesh to include or leave out separate pieces of it. **Only** keeps just that piece, and **Locate** shows where it is.

The necklace is fitted to the pose the avatar is in right now, so pose it first.

## Measurements

**Advanced → Measurements** shows how close each part is to the body.

- **Show measurements in the Scene view** draws the fitted shape as lines and marks the closest point.
- **Compare with automatic fit** puts your version beside the untouched one.
- **Override pendant clearance** and **Override clasp clearance** give that part its own gap. Otherwise it uses **Gap to body**. A negative gap lets the part sink in by that much. The pendant stays farther out if the cord it hangs on would otherwise come too close.
- **Inspect section** and **Show minimum** move the magnified cut along the cord.
- **Left Shoulder lift** and **Right Shoulder lift** appear once you lift a shoulder. **Narrow** moves only one spot, **Local** a few centimeters around it, and **Spread** the most, for the gentlest bend.

The symbols mean:

| Symbol | Meaning |
| --- | --- |
| Red **!** | Too close to the body, or the cord folds back on itself. |
| Red **X** | The cord passes through itself. |
| Amber **~** | An overlap you allowed, or a sharp bend. Check that you like how it looks. |

## Saved fits

Every bake is kept, starting from the original necklace each time, so repeated bakes never wear the shape down. **Advanced → Saved fits** lists them.

- **Switch to fit** puts that version back on the necklace.
- **Refit** starts a new fit from its settings.
- **Restore Original** returns to the necklace from before the first fit.

If you changed the necklace by hand after baking, the tool asks before replacing your edits.

Unpacking a prefab keeps the saved fits. A copy of a necklace, an avatar or a whole scene gets its own list when you choose the copy in the window, and changing one never changes the other. The copy must be wearing a fit at that moment. If it wears the original shape, it starts with an empty list.

Each fit is a mesh file in `Assets/AvatarAccessoryFitter`. If you delete one that a necklace is wearing, **Restore Original** repairs the necklace.
