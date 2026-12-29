# Accessory fitting

The [Necklace Fitter](README.md#fit-a-necklace) uses a few names for parts of the necklace, measurements and saved fits. This glossary also explains the terms you'll see in the code.

## Necklace parts

| Term | Meaning |
| --- | --- |
| Cord | The flexible strand that wraps around the neck and runs over the shoulders. |
| Clasp | The fastener. It turns with the cord and keeps its size and shape. |
| Pendant | The main ornament that hangs from the cord. It can swing without bending. |
| Charm | Any other ornament on the cord. It keeps its size and its place along the cord. A hanging charm can swing. |
| Bead | A charm that sits on the cord. It turns with the cord and has no swing of its own. |
| Attachment point | The spot where the cord passes through or connects to a pendant or charm. |
| Swing pivot | The point the pendant turns around. It can be at the attachment point or a short distance away. |

## Shape and placement

**Fit pose** is the avatar's pose while you fit the necklace. The pendant's **resting orientation** is the direction it faces and how far it tilts in that pose before it swings.

The **fitting surface** is the skin, clothing or fur you select under **The necklace lies over**. Where layers overlap, the outermost selected layer supports the necklace. You can choose how far the necklace sinks into fur.

The **cord path** runs along the center of the cord. It can form a loop or run between two ends that meet at the clasp or pendant.

The **drape** is the curve the cord makes between points that support it. **Front drop** measures how low it hangs at the pendant's attachment point. Without a pendant, the fitter measures at the front mark on the cord path.

The **automatic fit** is the shape and position the fitter suggests. A **manual correction** changes that fit. For example, you can lift the cord over one shoulder or widen the drape.

## Gaps and fur

**Clearance** measures the distance between the outside of a part and the fitting surface. **Requested clearance** is the smallest gap you ask the fitter to leave for that part.

| Clearance | What you see |
| --- | --- |
| 2 mm | The part sits 2 mm above the mesh. |
| 0 mm | The part touches the mesh. |
| -2 mm | The part goes 2 mm into the mesh. A requested clearance of -2 mm allows this much overlap. |

**Lie on fur** adjusts the height of the necklace. At one end of the slider the necklace rests on the skin under the fur. At the other it rests on the fur tips.

**Press fur** moves stray tips under the necklace on the avatar copy used for upload or Play mode. Thick fur stays in place. The fitter allows overlap with pressed fur and still checks the gap to the skin.

## Cord problems

| Term | What to look for |
| --- | --- |
| Self-intersection | Two sections of cord pass through each other. Rotate the view to check whether they only appear to cross. |
| Reversal | The cord doubles back along its path. This can happen even if the cord never crosses itself. |
| Kink | The cord bends sharply over a short distance. Lifting one point much higher than its neighbors can cause a kink. |

## Movement

A **body change** happens when a blend shape moves the skin or clothing under the necklace. Breathing is one example. The fitter can bend the cord to follow the change while keeping the pendant rigid.

**Swing** is the motion a PhysBone gives the necklace. The pendant turns around its swing pivot. Hanging charms turn around their attachment points. The front of the cord can bend in two sections, and the sides can move independently. The fitter sets limits based on the room each part has in the fit pose.

## Saving and restoring a fit

| Term | What happens in Unity |
| --- | --- |
| Planned fit | **Apply the Fit** saves your choices on **Fitted Necklace**. The scene necklace stays in place. The fitter places and shapes it on a copy for upload or Play mode. |
| Original setup | The fitter records the necklace as it was before the first permanent fit, including your earlier adjustments. |
| Bake | **Change the necklace for good** puts the fitted meshes on the necklace in your scene and saves a version. |
| Fit version | A saved permanent fit includes the mesh and the settings that produced it. |
| Bake anyway | You accept a warning for one permanent fit. The fitter records the warning with that version. |
| Refit | Start a new fit with a saved version's settings and the original mesh. |
| Restore original | For a planned fit, **Restore Original** removes the component and keeps the attachment. For a permanent fit, it brings back the original setup. |
