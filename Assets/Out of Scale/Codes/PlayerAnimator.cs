using UnityEngine;

namespace OutOfScale
{
    // Copy of More of You's PlayerAnimator, driven by the Out of Scale FPSController.
    // Animates Banana Man from the FPSController's real velocity.
    // With an Animator Controller (Tools > More of You > Build Banana Man Animator) it drives:
    //   Speed       float  0 = idle, 1 = walking at moveSpeed (blend tree input)
    //   MotionSpeed float  playback multiplier so feet roughly match ground speed
    // Without one it falls back to a procedural walk: swings the humanoid leg/arm bones directly.
    [RequireComponent(typeof(Animator))]
    public class PlayerAnimator : MonoBehaviour
    {
        public FPSController controller;

        [Tooltip("Ground speed (m/s) the walk clip was authored at. Mixamo 'Walking' is about 1.4.")]
        public float walkClipSpeed = 1.4f;
        public float speedDampTime = 0.1f;

        [Tooltip("Shrinks the head bone so it doesn't block the first-person camera.")]
        public bool hideHeadInFirstPerson = true;

        [Header("Procedural Walk (no clips)")]
        [Tooltip("Metres per full stride (left + right step).")]
        public float strideLength = 1.6f;
        public float legSwing = 30f;
        public float kneeBend = 40f;
        public float armSwing = 25f;
        [Tooltip("Rotates the arms down from the T-pose to the sides.")]
        public float armDownAngle = 75f;
        public float elbowBend = 15f;

        private static readonly int SpeedId = Animator.StringToHash("Speed");
        private static readonly int MotionSpeedId = Animator.StringToHash("MotionSpeed");

        private Animator animator;
        private Transform head;

        // Bones and their bind-pose local rotations, in parent-before-child order
        private Transform[] bones;
        private Quaternion[] bindRotations;
        private float phase;
        private float smoothSpeed01;
        private Vector3 lastPosition;

        [Tooltip("Full-speed reference (m/s) when there is no FPSController, e.g. on the clone.")]
        public float referenceSpeed = 1.2f;

        void Awake()
        {
            animator = GetComponent<Animator>();
            animator.applyRootMotion = false;

            if (controller == null)
                controller = GetComponentInParent<FPSController>();
            lastPosition = transform.position;

            if (animator.isHuman)
            {
                head = animator.GetBoneTransform(HumanBodyBones.Head);
                CacheBones();
            }
        }

        void Update()
        {
            float speed = GetPlanarSpeed();
            float maxSpeed = controller != null ? controller.moveSpeed : referenceSpeed;
            float speed01 = maxSpeed > 0f ? Mathf.Clamp01(speed / maxSpeed) : 0f;
            bool grounded = controller == null || controller.IsGrounded;

            if (animator.runtimeAnimatorController == null)
            {
                smoothSpeed01 = Mathf.Lerp(smoothSpeed01, grounded ? speed01 : 0f, 1f - Mathf.Exp(-10f * Time.deltaTime));
                phase += speed / strideLength * Mathf.PI * 2f * Time.deltaTime;
                return;
            }

            animator.SetFloat(SpeedId, speed01, speedDampTime, Time.deltaTime);

            // Speed the walk cycle up/down with ground speed, within a range that still looks natural
            float motionSpeed = speed > 0.1f ? Mathf.Clamp(speed / walkClipSpeed, 0.6f, 2.2f) : 1f;
            animator.SetFloat(MotionSpeedId, motionSpeed);
        }

        // Player: real Rigidbody velocity. Anything else (e.g. the clone): measured from movement.
        float GetPlanarSpeed()
        {
            if (controller != null)
                return controller.PlanarVelocity.magnitude;

            Vector3 delta = transform.position - lastPosition;
            lastPosition = transform.position;
            delta.y = 0f;
            return Time.deltaTime > 0f ? delta.magnitude / Time.deltaTime : 0f;
        }

        void LateUpdate()
        {
            if (animator.runtimeAnimatorController == null && bones != null)
                ApplyProceduralWalk();

            // After the skeleton is posed this frame
            if (hideHeadInFirstPerson && head != null)
                head.localScale = Vector3.one * 0.001f;
        }

        enum B { LUpperLeg, LLowerLeg, RUpperLeg, RLowerLeg, LUpperArm, LLowerArm, RUpperArm, RLowerArm }

        void CacheBones()
        {
            HumanBodyBones[] ids =
            {
                HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg,
                HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg,
                HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm,
                HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm,
            };

            bones = new Transform[ids.Length];
            bindRotations = new Quaternion[ids.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                bones[i] = animator.GetBoneTransform(ids[i]);
                if (bones[i] == null)
                {
                    bones = null;
                    return;
                }
                bindRotations[i] = bones[i].localRotation;
            }
        }

        void ApplyProceduralWalk()
        {
            float swing = Mathf.Sin(phase) * smoothSpeed01;
            // Knee bends while that leg swings forward
            float leftKnee = Mathf.Max(0f, Mathf.Cos(phase)) * smoothSpeed01;
            float rightKnee = Mathf.Max(0f, -Mathf.Cos(phase)) * smoothSpeed01;

            Vector3 right = transform.right;
            Vector3 forward = transform.forward;

            // Negative angle about the character's right axis = swing forward
            Pose(B.LUpperLeg, Quaternion.AngleAxis(-swing * legSwing, right));
            Pose(B.LLowerLeg, Quaternion.AngleAxis(leftKnee * kneeBend, right));
            Pose(B.RUpperLeg, Quaternion.AngleAxis(swing * legSwing, right));
            Pose(B.RLowerLeg, Quaternion.AngleAxis(rightKnee * kneeBend, right));

            // Arms down to the sides first, then swing opposite to the legs
            Pose(B.LUpperArm, Quaternion.AngleAxis(swing * armSwing, right) * Quaternion.AngleAxis(armDownAngle, forward));
            Pose(B.LLowerArm, Quaternion.AngleAxis(-elbowBend, right));
            Pose(B.RUpperArm, Quaternion.AngleAxis(-swing * armSwing, right) * Quaternion.AngleAxis(-armDownAngle, forward));
            Pose(B.RLowerArm, Quaternion.AngleAxis(-elbowBend, right));
        }

        // Rebuild from the bind pose each frame, then rotate in world space
        void Pose(B bone, Quaternion worldOffset)
        {
            Transform t = bones[(int)bone];
            t.rotation = worldOffset * (t.parent.rotation * bindRotations[(int)bone]);
        }
    }
}
