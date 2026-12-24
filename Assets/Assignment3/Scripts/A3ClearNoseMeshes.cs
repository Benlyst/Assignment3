using UnityEngine;

namespace A3
{
    // Models for A3ClearNose, made by Tools > Assignment 3 > Cessna: Clear Nose.
    public class A3ClearNoseMeshes : ScriptableObject
    {
        [System.Serializable] public class Part { public Mesh full, cut; }
        public Part[] parts;
        public Mesh deck, pane;      // in the aircraft's own metres: dark cover under the line of sight, and the see-through nose
    }
}
