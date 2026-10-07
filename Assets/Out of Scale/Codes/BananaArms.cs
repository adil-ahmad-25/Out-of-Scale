using UnityEngine;

namespace OutOfScale
{
    // Reaches Banana Man's own arms to the hand targets under the camera, so his real hands
    // hold the Scale Gun and Ultra Glove in first person.
    // A two-bone solve in LateUpdate: works without an Animator Controller (unlike OnAnimatorIK)
    // and runs after PlayerAnimator's procedural walk, so it overrides the arm swing.
    [DefaultExecutionOrder(100)]
    [RequireComponent(typeof(Animator))]
    public class BananaArms : MonoBehaviour
    {
        public Transform leftHandTarget;
        public Transform rightHandTarget;

        [Tooltip("Which way the elbows point, in the character's space (x is flipped for the left arm).")]
        public Vector3 elbowHint = new Vector3(0.6f, -1f, -0.3f);
        [Tooltip("Turn the hands to match the targets. Leave off if the hands twist oddly.")]
        public bool matchHandRotation;

        private Transform leftUpper, leftLower, leftHand;
        private Transform rightUpper, rightLower, rightHand;
        private bool cached;

        void Awake()
        {
            CacheBones();
        }

        void LateUpdate()
        {
            Apply();
        }

        // Public so the editor preview capture can pose the arms outside Play mode
        public void Apply()
        {
            if (!cached && !CacheBones())
                return;

            Solve(leftUpper, leftLower, leftHand, leftHandTarget, -1f);
            Solve(rightUpper, rightLower, rightHand, rightHandTarget, 1f);
        }

        bool CacheBones()
        {
            var animator = GetComponent<Animator>();
            if (!animator.isHuman)
            {
                Debug.LogWarning("BananaArms needs a Humanoid rig.", this);
                enabled = false;
                return false;
            }

            leftUpper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            leftLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            rightUpper = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            rightLower = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            cached = true;
            return true;
        }

        void Solve(Transform upper, Transform lower, Transform hand, Transform target, float side)
        {
            if (upper == null || lower == null || hand == null || target == null)
                return;

            Vector3 shoulder = upper.position;
            float upperLength = Vector3.Distance(shoulder, lower.position);
            float lowerLength = Vector3.Distance(lower.position, hand.position);

            Vector3 toTarget = target.position - shoulder;
            Vector3 dir = toTarget.normalized;
            // Out of reach: the arm straightens toward the target instead of snapping
            float dist = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(upperLength - lowerLength) + 0.001f, upperLength + lowerLength - 0.001f);

            Vector3 hint = transform.TransformDirection(new Vector3(elbowHint.x * side, elbowHint.y, elbowHint.z));
            Vector3 bend = Vector3.ProjectOnPlane(hint, dir);
            if (bend.sqrMagnitude < 1e-6f)
                bend = Vector3.ProjectOnPlane(-transform.up, dir);
            bend.Normalize();

            // Law of cosines gives the shoulder angle; the elbow sits on that cone, toward the hint
            float cosShoulder = (upperLength * upperLength + dist * dist - lowerLength * lowerLength) / (2f * upperLength * dist);
            float shoulderAngle = Mathf.Acos(Mathf.Clamp(cosShoulder, -1f, 1f));
            Vector3 elbow = shoulder + (dir * Mathf.Cos(shoulderAngle) + bend * Mathf.Sin(shoulderAngle)) * upperLength;

            upper.rotation = Quaternion.FromToRotation(lower.position - shoulder, elbow - shoulder) * upper.rotation;
            lower.rotation = Quaternion.FromToRotation(hand.position - lower.position, target.position - lower.position) * lower.rotation;

            if (matchHandRotation)
                hand.rotation = target.rotation;
        }
    }
}
