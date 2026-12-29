using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    [CustomEditor(typeof(FittedNecklace))]
    sealed class FittedNecklaceEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var necklace = ((FittedNecklace)target).gameObject;
            EditorGUILayout.HelpBox("Open the fitter to preview this necklace. Its placement and shape are applied to the copy of your avatar used for upload or Play mode.", MessageType.Info);
            using (new EditorGUI.DisabledScope(Application.isPlaying || EditorUtility.IsPersistent(necklace)))
                if (GUILayout.Button("Open the Necklace Fitter")) NecklaceFitterWindow.Open(necklace);
            NecklaceFitterWindow.DrawReport();
        }
    }
}
