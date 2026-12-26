using System;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>Changes to the scene that the user can undo. While an avatar is built they happen on a copy, where nothing should be undone.</summary>
    static class SceneEdit
    {
        static bool Undoable => !NecklaceHistory.Building;

        internal static void Record(Object item, string action)
        {
            if (Undoable) Undo.RecordObject(item, action);
        }

        /// <summary>For something that changes more than once in one step. Redo mixes up the order of two <see cref="Record"/> calls.</summary>
        internal static void RecordWhole(Object item, string action)
        {
            if (Undoable) Undo.RegisterCompleteObjectUndo(item, action);
        }

        internal static void Created(Object item, string action)
        {
            if (Undoable) Undo.RegisterCreatedObjectUndo(item, action);
        }

        internal static void Destroy(Object item)
        {
            if (Undoable) Undo.DestroyObjectImmediate(item);
            else Object.DestroyImmediate(item);
        }

        internal static Component Add(GameObject node, Type type) => Undoable ? Undo.AddComponent(node, type) : node.AddComponent(type);
    }
}
