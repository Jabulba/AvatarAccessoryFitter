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
            EditorGUILayout.HelpBox("This necklace gets its fitted shape when you upload the avatar or press Play. Here it only stands in its place.", MessageType.Info);
            using (new EditorGUI.DisabledScope(Application.isPlaying || EditorUtility.IsPersistent(necklace)))
                if (GUILayout.Button("Open the Necklace Fitter")) NecklaceFitterWindow.Open(necklace);
            NecklaceFitterWindow.DrawReport();
        }
    }
}
