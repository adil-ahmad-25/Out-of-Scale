using UnityEngine;

// Pulls Banana Man's real hands to the hand targets under the camera, so the arms
// stay in the first-person view and follow where you look.
// Needs an Animator Controller with IK Pass enabled (Build Banana Man Animator does this).
[RequireComponent(typeof(Animator))]
public class HandIK : MonoBehaviour
{
    public Transform leftHandTarget;
    public Transform rightHandTarget;

    [Range(0f, 1f)] public float positionWeight = 1f;
    [Tooltip("Match the targets' rotation too. Leave low if the hands twist oddly.")]
    [Range(0f, 1f)] public float rotationWeight = 0f;

    private Animator animator;

    void Awake()
    {
        animator = GetComponent<Animator>();
    }

    void OnAnimatorIK(int layerIndex)
    {
        ApplyHand(AvatarIKGoal.LeftHand, leftHandTarget);
        ApplyHand(AvatarIKGoal.RightHand, rightHandTarget);
    }

    void ApplyHand(AvatarIKGoal goal, Transform target)
    {
        if (target == null)
        {
            animator.SetIKPositionWeight(goal, 0f);
            animator.SetIKRotationWeight(goal, 0f);
            return;
        }

        animator.SetIKPositionWeight(goal, positionWeight);
        animator.SetIKRotationWeight(goal, rotationWeight);
        animator.SetIKPosition(goal, target.position);
        animator.SetIKRotation(goal, target.rotation);
    }
}
