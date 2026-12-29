# Accessory fitting

An avatar creator fits an accessory to a particular avatar. A necklace fit describes where the cord sits and how the pendant hangs.

## Language

**Cord**

The continuous, flexible part of a necklace that wraps around the neck and passes over the shoulders.

**Cord path**

The line through the center of the **cord** along its length. It can form a closed loop or run between two ends that meet at a **clasp** or **pendant**.

**Self-intersection**

Two separate sections of the **cord** pass through each other in three dimensions. Sections can appear to cross from one viewing angle while remaining apart.

**Reversal**

A local fold where the **cord path** doubles back along the route it just followed. A reversal can occur without a **self-intersection**.

**Kink**

A sharp bend concentrated in a short stretch of the **cord path**. A kink can appear when a **manual correction** lifts one point much farther than its neighbors.

**Clasp**

The rigid fastener on a necklace. It moves and turns with the **cord** while keeping its shape and size.

**Pendant**

The rigid ornament suspended from the **cord**. It can swing without changing shape.

**Charm**

Any other ornament on the **cord**. It keeps its size and its relative place along the **cord**. Most charms hang down like the **pendant** and can swing.

**Bead**

A **charm** that sits on the **cord** instead of hanging from it. It turns with the **cord** and does not swing by itself.

**Attachment point**

The place where the **cord** passes through or connects to the **pendant** or a **charm**. The two parts meet here even when their sizes differ.

**Swing pivot**

The point around which the **pendant** swings. It can coincide with the **attachment point** or sit at an offset from it.

**Swing**

The movement that a PhysBone gives the **pendant** around its **swing pivot**, each hanging **charm** around its **attachment point** and the front of the **cord** in two halves, the upper one around the middle between the shoulders. The sides of the cord can also move on their own. Each ends at a limit that keeps it out of the **fitting surface**.

**Resting orientation**

The way the **pendant** faces and tilts relative to the avatar in the **fit pose** before any swing.

**Fit pose**

The avatar pose the creator chooses when fitting an accessory.

**Fitting surface**

The surface the creator chooses for the accessory to follow in the **fit pose**. It can include skin, clothing or both, with the outermost selected layer taking precedence where they overlap. Fur is the exception, see **lie on fur**.

**Lie on fur**

How far the accessory rises out of fur, from sinking in, where it rests on the body underneath, to lying on top. The fur itself does not change.

**Press fur**

Move tips of fur that still cover the accessory underneath it, on the copy of the avatar that is uploaded or played. Fur that is too thick stays as it is. The accessory may sink into fur that is pressed, but not into the body.

**Clearance**

The signed distance from the outside of an accessory part to the **fitting surface**. Positive values mean a gap, zero means contact and negative values mean overlap.

**Requested clearance**

The minimum **clearance** allowed anywhere on a particular part. A negative value allows that much overlap.

**Drape**

The curve the **cord** takes where it hangs freely between points of support.

**Front drop**

How low the front of the **cord** hangs in the **fit pose**. Its height is measured at the **attachment point** or, for a necklace without a **pendant**, at the marked front point on the **cord path**.

**Automatic fit**

The proposed shape and placement of the necklace on the chosen **fitting surface** in the **fit pose**, before any **manual corrections**.

**Manual correction**

An adjustment the creator makes to the **cord path** relative to the **automatic fit**, such as lifting the **cord** at one shoulder or widening the **drape**.

**Body change**

A change of the **fitting surface** that a blend shape of the avatar makes in game, such as breathing or a muscle slider. The necklace can follow it, with the **cord** bending and the **pendant** moving as one rigid part.

**Original setup**

The accessory as the creator had it just before the first fit, including any adjustments they had already made.

**Bake**

Save the adjusted shape as a new **fit version** on the selected accessory in the scene while keeping its **original setup** available. The window calls this changing the necklace for good.

**Planned fit**

The fitting choices of an accessory without the resulting shape. The accessory in the scene is only moved to its place. The fit is made on a copy of the avatar for every upload and in Play mode. The window calls this applying the fit.

**Bake anyway**

A **bake** the creator explicitly approves despite unresolved fit problems. Approval applies only to that **fit version**, which keeps a record of the warnings.

**Fit version**

One saved fit of a particular accessory, including the shape and the fitting choices that produced it.

**Refit**

Revise a **fit version** using its fitting choices and the shape from the **original setup**.

**Restore original**

Return a fitted accessory to its **original setup**, even after several fits.
