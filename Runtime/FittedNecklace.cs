using System;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>A necklace that takes its fitted shape on the copy of the avatar that is uploaded or played. In the scene it stays as it is.</summary>
    [AddComponentMenu(""), DisallowMultipleComponent]
#if AAF_VRCHAT
    public sealed class FittedNecklace : MonoBehaviour, VRC.SDKBase.IEditorOnly
#else
    public sealed class FittedNecklace : MonoBehaviour
#endif
    {
        [SerializeReference] internal FitPlan plan;
    }

    /// <summary>What the Editor needs to make the fit.</summary>
    [Serializable]
    public abstract class FitPlan { }
}
