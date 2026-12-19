// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using UnityEngine;
namespace AvatarTools.Obfuscation.Validation
{
    // Runtime assembly is necessary for Unity's AddComponent in the synthetic test.
    public sealed class UnknownShapeDriver : MonoBehaviour
    {
        [System.Serializable]
        public sealed class Link
        {
            [SerializeReference] public Link next;
            public Texture2D image;
        }
        [SerializeReference] public Link graph;
    }
}
