using UnityEngine;

namespace A3
{
    // Lighter copies of the heaviest models at the airport, for the Quest. Made by Tools > Assignment 3 > VR > Set Up Quest 3 Build
    // and used by A3Quest while playing; the original models are not changed.
    public class A3LightMeshes : ScriptableObject
    {
        [System.Serializable] public class Entry { public Mesh source, near, far; }
        public Entry[] entries = new Entry[0];
    }
}
