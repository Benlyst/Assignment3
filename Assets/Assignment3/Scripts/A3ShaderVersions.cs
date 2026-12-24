using UnityEngine;

namespace A3
{
    // Stand-in materials for the looks the game makes while it runs (glossy paint, glass, glowing windows...). They only exist so the
    // headset build keeps the shader versions for them. Written by A3VRSetup after playing with "Preview Quest 3 Graphics" on.
    public class A3ShaderVersions : ScriptableObject { public Material[] keep = new Material[0]; }
}
