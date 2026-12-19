using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitter
    {
        [Serializable]
        sealed class SurfaceChoice
        {
            [SerializeField] GameObject source;
            [SerializeField] string label;

            internal GameObject Source => source;
            internal string Label => source ? source.name : label;

            internal SurfaceChoice(GameObject source)
            {
                this.source = source;
                label = source.name;
            }
        }

        [SerializeField] List<SurfaceChoice> surfaceChoices = new();

        public void AddFittingSurface(GameObject source)
        {
            if (!IsSceneSurface(source) || surfaceChoices.Exists(choice => choice.Source == source)) return;
            RecordSurfaceEdit("Add fitting surface");
            surfaceChoices.Add(new SurfaceChoice(source));
        }

        public void ReplaceFittingSurface(int index, GameObject source)
        {
            if (!IsSceneSurface(source) || surfaceChoices.Exists(choice => choice.Source == source)) return;
            RecordSurfaceEdit("Replace fitting surface");
            surfaceChoices[index] = new SurfaceChoice(source);
        }

        public void RemoveFittingSurface(int index)
        {
            RecordSurfaceEdit("Remove fitting surface");
            surfaceChoices.RemoveAt(index);
        }

        static bool IsSceneSurface(GameObject source) => source && source.scene.IsValid();

        void RecordSurfaceEdit(string label)
        {
            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, label);
        }

        /// <summary>Capture the currently evaluated pose without changing the selection or scene.</summary>
        public FittingSurfacePreview CaptureFittingSurface()
        {
            var triangles = new List<FittingSurfaceTriangle>();
            var selections = new List<FittingSurfaceSelection>(surfaceChoices.Count);
            foreach (var choice in surfaceChoices)
            {
                string problem = FittingSurfaceCapture.Append(choice.Source, triangles);
                selections.Add(new FittingSurfaceSelection(choice.Source, choice.Label, problem));
            }
            return new FittingSurfacePreview(triangles, selections);
        }
    }
}
