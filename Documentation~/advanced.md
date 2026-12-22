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

Click a piece in the Scene view or in the list, then set its role. There can be only one of each of the first three. If the clasp is welded to the cord, separate them in Blender first.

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
- **Try other surfaces** previews the necklace on a different selection before you commit to it.
- **Override pendant clearance** and **Override clasp clearance** give that part its own gap. Otherwise it uses **Gap to body**. A negative gap lets the part sink in by that much.
- **Inspect section** and **Show minimum** move the magnified cut along the cord.
- **Span** sets how much of the cord a shoulder lift affects.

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

## Matching PC or mobile necklace

This links the PC and mobile versions of the same necklace so that you can jump between them with **Switch to counterpart**. It does not copy settings. The link lasts until you close the window.

## Generated meshes

**Manage Generated Meshes** lists the files created by baking and where they are used. **Select for deletion** offers to delete one for good. This cannot be undone, and a necklace still using that file will lose its shape. **Restore Original** repairs it.
