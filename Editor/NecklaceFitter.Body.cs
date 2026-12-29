using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // The body around the avatar's neck. Working it out takes longer than the fit itself, so it is kept until something changes
    // and another thread can prepare it.
    public sealed partial class NecklaceFitter
    {
        sealed class BodyCache
        {
            /// <summary>The meshes this was made from, and with the chosen amounts of fur.</summary>
            internal Hash128 Meshes, Signature;
            internal BodyVolume Bare;
            internal IReadOnlyList<FittingSurfaceTriangle> Skin;
            internal BodyVolume.Fur Fur;
            internal readonly List<(GameObject Source, BodyVolume.Fur Fur)> Sunk = new();
            /// <summary>The tallest mesh, which is the body itself.</summary>
            internal GameObject Body;
            /// <summary>What holds the cord and the pendant. This is one and the same unless they are set to different amounts of fur.</summary>
            internal BodyVolume Volume, PendantVolume;
            internal FittingSurfacePreview Support, PendantSupport;
            FittingSurfacePreview bareSupport;
            /// <summary>The body without any fur that holds the necklace.</summary>
            internal FittingSurfacePreview BareSupport => bareSupport ??= Volume == Bare ? Support : FittingSurfacePreview.Layer(Bare.Skin, Support.Selections[0]);

            /// <summary>The same meshes, for other amounts of fur.</summary>
            internal BodyCache(Hash128 meshes, Hash128 signature, BodyCache same)
            {
                (Meshes, Signature) = (meshes, signature);
                if (same?.Meshes != meshes) return;
                (Bare, Skin, Fur, Body, bareSupport) = (same.Bare, same.Skin, same.Fur, same.Body, same.bareSupport);
                Sunk.AddRange(same.Sunk);
            }
        }

        /// <summary>How much the necklace lies on the fur of the body, on every mesh it sinks into, and behind the neck.</summary>
        readonly struct FurAmounts
        {
            internal readonly float Cord, Pendant;
            internal readonly bool Back;
            internal readonly float[] Sunk;

            internal FurAmounts(float cord, float pendant, bool back, float[] sunk) => (Cord, Pendant, Back, Sunk) = (cord, pendant, back, sunk);
        }

        BodyCache lastBody;
        // The body that another thread works on, and what it is for.
        Task<BodyCache> preparing;
        Hash128 preparedFor;
        volatile float prepared;
        /// <summary>How far the other thread is, from 0 to 1.</summary>
        internal float Prepared => preparing == null ? 0 : prepared;
        /// <summary>How often the other thread has started. More than once for one change means that the avatar keeps moving.</summary>
        internal int Preparations { get; private set; }

        AvatarNeck? lastNeck;

        AvatarNeck? NeckFor(FittingSurfacePreview surface)
        {
            var neck = AvatarNeck.Find(surface.Selections.Select(s => s.Source).Append(avatar ? avatar : necklace));
            return neck is AvatarNeck now && lastNeck is AvatarNeck last && now.SamePlace(last) ? last : lastNeck = neck;
        }

        /// <summary>The body around the avatar's neck, or null when the surface does not include one.</summary>
        BodyCache BodyFor(FittingSurfacePreview surface)
        {
            if (NeckFor(surface) is not AvatarNeck neck)
            {
                lastBody = null;
                return null;
            }
            var (meshes, signature) = SignaturesOf(surface, neck);
            if (lastBody == null || lastBody.Signature != signature)
            {
                // Waiting for the other thread is faster than starting over.
                bool ready = preparing != null && preparedFor == signature && Finished(preparing);
                lastBody = ready ? preparing.Result : WorkOutBody(surface, neck, meshes, signature)();
                if (ready) preparing = null;
            }
            return lastBody.Bare == null || lastBody.Support.Triangles.Count == 0 ? null : lastBody;
        }

        // Nobody would notice that the other thread failed, because the same is worked out again here.
        bool Finished(Task task)
        {
            try { while (!task.Wait(50)) Progress.Report(.4f * prepared); }
            catch (System.AggregateException error) { Debug.LogException(error.InnerException); }
            return task.Status == TaskStatus.RanToCompletion;
        }

        /// <summary>Let another thread work out what the next fit needs and what takes longest. Returns true until that is ready.</summary>
        /// <remarks>A fit asked for before that waits for it. When something changes in the meantime, the result is thrown away.</remarks>
        internal bool IsPreparing()
        {
            if (preparing is { IsCompleted: false }) return true;
            if (!necklace || !HasFittingSurface) return false;
            // Reading the meshes for the first time. Everything else needs them.
            foreach (var choice in surfaceChoices) if (choice.IsPreparing(.015)) return true;
            var surface = CaptureFittingSurface();
            if (!surface.HasUsableSurface || NeckFor(surface) is not AvatarNeck neck) return false;
            var (meshes, signature) = SignaturesOf(surface, neck);
            if (lastBody?.Signature == signature || preparing != null && preparedFor == signature) return false;
            var work = WorkOutBody(surface, neck, meshes, signature);
            (preparedFor, prepared) = (signature, .1f);
            Preparations++;
            preparing = Task.Run(() =>
            {
                var body = work();
                prepared = .75f;
                if (body.Bare == null) return body;
                body.Fur ??= body.Bare.Measure(body.Skin);
                _ = body.Support.ClearanceIndex;
                prepared = .9f;
                _ = body.PendantSupport.ClearanceIndex;
                return body;
            });
            return true;
        }

        (Hash128 meshes, Hash128 signature) SignaturesOf(FittingSurfacePreview surface, AvatarNeck neck)
        {
            var meshes = surface.Signature;
            neck.Append(ref meshes);
            foreach (var selection in surface.Selections) meshes.Append(FurOn(selection.Source) < 1 ? 1 : 0);
            var signature = meshes;
            AppendFur(ref signature, surface);
            return (meshes, signature);
        }

        /// <summary>Asks Unity for everything it needs right away. What it returns can run on any thread.</summary>
        System.Func<BodyCache> WorkOutBody(FittingSurfacePreview surface, AvatarNeck neck, Hash128 meshes, Hash128 signature)
        {
            var body = new BodyCache(meshes, signature, lastBody);
            // The covers over the body are not a mesh of the avatar, but they stand for this one.
            var like = surface.Selections.FirstOrDefault(selection => selection.Problem == null);
            if (body.Skin != null)
            {
                var amounts = AmountsFor(body);
                return () => Cover(amounts);
            }
            var meshAmounts = surface.Selections.Select(selection => FurOn(selection.Source)).ToArray();
            var (cordFur, pendantFur, furAtBack) = (Fur, PendantFur, FurAtBack);
            return () =>
            {
                var (main, skin, clothes, sunk) = Layers(surface, meshAmounts);
                (body.Body, body.Skin) = (main, skin);
                var chosen = new FurAmounts(cordFur, pendantFur, furAtBack, sunk.Select(item => item.Amount).ToArray());
                var volume = new BodyVolume(neck, sunk.Count == 0 ? surface.Triangles : skin.Concat(clothes).ToList(), clothes, surface.Triangles);
                prepared = .4f;
                if (new NecklaceDrape(volume, false).HasNeck) body.Bare = volume;
                if (body.Bare != null)
                    foreach (var (source, faces, _) in sunk) body.Sunk.Add((source, volume.Measure(faces)));
                return Cover(chosen);
            };

            BodyCache Cover(FurAmounts amounts)
            {
                if (body.Bare == null) return body;
                (body.Volume, body.PendantVolume) = Furry(body, amounts);
                body.Support = FittingSurfacePreview.Layer(body.Volume.Skin, like);
                body.PendantSupport = body.PendantVolume == body.Volume ? body.Support : FittingSurfacePreview.Layer(body.PendantVolume.Skin, like);
                return body;
            }
        }

        FurAmounts AmountsFor(BodyCache body) => new(Fur, PendantFur, FurAtBack, body.Sunk.Select(item => FurOn(item.Source)).ToArray());

        static (BodyVolume cord, BodyVolume pendant) Furry(BodyCache cache, FurAmounts amounts)
        {
            float width = cache.Bare.Frame.Shoulders;
            var sunk = cache.Sunk.Select((item, i) => (item.Fur, amounts.Sunk[i])).ToList();
            BodyVolume On(float amount) => cache.Bare.With(amount > 0 ? cache.Fur ??= cache.Bare.Measure(cache.Skin) : null,
                FurRise(amount) * width, amounts.Back, sunk);
            var cord = On(amounts.Cord);
            return (cord, amounts.Pendant == amounts.Cord ? cord : On(amounts.Pendant));
        }

        /// <summary>Split what was chosen into the body itself, which is the tallest mesh, clothing, and fur the necklace may sink into.
        /// Clothing is there on purpose, so it is never treated as fur.</summary>
        /// <param name="amounts">How much the necklace lies on each mesh.</param>
        static (GameObject main, List<FittingSurfaceTriangle> skin, List<FittingSurfaceTriangle> clothes, List<(GameObject Source, List<FittingSurfaceTriangle> Faces, float Amount)> sunk)
            Layers(FittingSurfacePreview surface, float[] amounts)
        {
            static List<FittingSurfaceTriangle> Faces(IEnumerable<FittingSurfacePiece> pieces)
            {
                var faces = new List<FittingSurfaceTriangle>(pieces.Sum(piece => piece.Faces.Count));
                foreach (var piece in pieces) faces.AddRange(piece.Faces);
                return faces;
            }
            var meshes = surface.Selections.Select((selection, i) => (selection.Source, Amount: amounts[i], Pieces: selection.Pieces.Where(piece => piece.Included && piece.Usable).ToList()))
                .Where(mesh => mesh.Pieces.Count > 0)
                .OrderByDescending(mesh => mesh.Pieces.Max(piece => piece.Bounds.max.y) - mesh.Pieces.Min(piece => piece.Bounds.min.y)).ToList();
            var worn = meshes.Skip(1).ToList();
            return (meshes.Select(mesh => mesh.Source).FirstOrDefault(), Faces(meshes.Take(1).SelectMany(mesh => mesh.Pieces)),
                Faces(worn.Where(mesh => mesh.Amount >= 1).SelectMany(mesh => mesh.Pieces)),
                worn.Where(mesh => mesh.Amount < 1).Select(mesh => (mesh.Source, Faces(mesh.Pieces), mesh.Amount)).ToList());
        }

        /// <summary>The surfaces that carry the cord and the pendant. On an avatar they leave out fur the necklace sinks into.</summary>
        (FittingSurfacePreview cord, FittingSurfacePreview pendant) SupportFor(FittingSurfacePreview surface) =>
            BodyFor(surface) is BodyCache body ? (body.Support, body.PendantSupport) : (surface, surface);
    }
}
