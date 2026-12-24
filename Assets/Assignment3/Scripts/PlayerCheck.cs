using UnityEngine;

namespace A3Extras
{
    // Used by the other scripts to recognise the player. Do not attach this to an object.
    public static class PlayerCheck
    {
        public static bool IsPlayer(Collider other)
        {
            return other.CompareTag("Player")
                || other.transform.root.CompareTag("Player")
                || other.GetComponentInParent<CharacterController>() != null;
        }
    }
}