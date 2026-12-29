using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

// Dungeon_Demo doors have different placed rotations but share an absolute
// 90-to-180 degree animation clip. Begin from each door's real closed pose.
public static class DungeonDoorMotion
{
    private const float OpenDuration = 1.35f;
    private const float OpenYaw = 180f;

    public static bool TryOpen(MonoBehaviour owner, Animator animator)
    {
        if (owner == null || animator == null ||
            owner.gameObject.scene.name != "Dungeon_Demo")
            return false;

        owner.StartCoroutine(Open(animator));
        return true;
    }

    private static IEnumerator Open(Animator animator)
    {
        Transform leaf = animator.transform;
        Quaternion closed = leaf.localRotation;
        // Preserve the existing open direction and endpoint for all three doors.
        float swing = Mathf.DeltaAngle(closed.eulerAngles.y, OpenYaw);
        Quaternion opened = Quaternion.AngleAxis(swing, Vector3.up) * closed;

        // The leaf and its solid collider share this transform. The Animator's
        // absolute clip must not fight the eased hinge motion.
        animator.enabled = false;
        leaf.localRotation = closed;

        float elapsed = 0f;
        while (elapsed < OpenDuration && leaf != null)
        {
            if (Time.deltaTime <= 0f)
            {
                yield return null;
                continue;
            }
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / OpenDuration);
            // Smooth acceleration, smooth deceleration, no overshoot or snap.
            float eased = t * t * (3f - 2f * t);
            leaf.localRotation = Quaternion.Slerp(closed, opened, eased);
            Physics.SyncTransforms();
            yield return null;
        }

        if (leaf != null)
        {
            leaf.localRotation = opened;
            Physics.SyncTransforms();
        }
    }
}
