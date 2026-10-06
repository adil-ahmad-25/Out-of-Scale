using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.HighDefinition;

// Hop into a collapsed clone with F. The clone lights up while in range and a prompt shows.
// On hop: the body you leave drops as a ragdoll (keeping your momentum) and becomes the clone;
// you take over the other body, which plays a get-up animation before control returns.
// Runs after GetUpAnimator so the camera follows the final head position each frame.
[DefaultExecutionOrder(100)]
[RequireComponent(typeof(FPSController))]
public class CloneHop : MonoBehaviour
{
    public GameObject clonePrefab;
    public float hopRange = 3.5f;
    public string prompt = "Press F to swap into the clone";

    [Header("Highlight")]
    public Color highlightColor = new Color(0.3f, 0.9f, 1f);
    [Tooltip("Emissive brightness in nits; HDRP needs large values to read under daylight exposure.")]
    public float highlightIntensity = 3000f;

    private FPSController fps;
    private Rigidbody rb;
    private CapsuleCollider capsule;
    private Transform model;
    private Transform head;
    private Transform hips;
    private GetUpAnimator getUp;
    private Vector3 cameraRest;
    private EyeOpenEffect eyes;

    private CloneRagdoll highlighted;
    private Renderer[] highlightedRenderers;
    private Material[][] originalMaterials;
    private Material highlightMaterial;
    private GUIStyle style;

    void Awake()
    {
        fps = GetComponent<FPSController>();
        rb = GetComponent<Rigidbody>();
        capsule = GetComponent<CapsuleCollider>();

        var animator = GetComponentInChildren<PlayerAnimator>().GetComponent<Animator>();
        model = animator.transform;
        head = animator.GetBoneTransform(HumanBodyBones.Head);
        hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        getUp = model.GetComponent<GetUpAnimator>();
        if (getUp == null)
            getUp = model.gameObject.AddComponent<GetUpAnimator>();

        cameraRest = fps.cameraHolder.localPosition;
        highlightMaterial = CreateHighlightMaterial();

        eyes = GetComponent<EyeOpenEffect>();
        if (eyes == null)
            eyes = gameObject.AddComponent<EyeOpenEffect>();
    }

    void Update()
    {
        if (getUp.IsPlaying)
        {
            SetHighlight(null);
            return;
        }

        CloneRagdoll candidate = FindCandidate();
        SetHighlight(candidate);

        if (candidate != null && Keyboard.current.fKey.wasPressedThisFrame)
            Hop(candidate);
    }

    // The nearest collapsed clone within range
    CloneRagdoll FindCandidate() => CloneRagdoll.Nearest(transform.position, hopRange, true);

    void Hop(CloneRagdoll target)
    {
        SetHighlight(null);

        // Read everything we need from the target before it is removed
        Transform targetHips = target.Hips;
        Transform targetModel = target.Animator.transform;
        var targetPose = CapturePose(targetModel);
        Vector3 hipsPosition = targetHips.position;
        Quaternion hipsRotation = targetHips.rotation;
        bool faceUp = IsFaceUp(target.Animator);
        Vector3 headDir = Vector3.ProjectOnPlane(target.Animator.GetBoneTransform(HumanBodyBones.Head).position - hipsPosition, Vector3.up);
        if (headDir.sqrMagnitude < 0.0001f)
            headDir = target.transform.forward;

        // The body we are leaving collapses where we stand, in our current pose, with our momentum
        Vector3 velocity = rb.linearVelocity;
        GameObject left = Instantiate(clonePrefab, transform.position, transform.rotation);
        var leftRagdoll = left.GetComponent<CloneRagdoll>();
        leftRagdoll.ragdollOnSpawn = false;
        ApplyPose(CapturePose(model), leftRagdoll.Animator.transform);
        leftRagdoll.Collapse(velocity);

        Destroy(target.gameObject);

        // Stand our capsule up where the target lies, facing along its body
        float groundY = hipsPosition.y - 0.2f;
        if (Physics.Raycast(hipsPosition + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 3f, fps.groundLayer, QueryTriggerInteraction.Ignore))
            groundY = hit.point.y;
        float centerAboveFeet = capsule.height * 0.5f - capsule.center.y;
        Vector3 destination = new Vector3(hipsPosition.x, groundY + centerAboveFeet + 0.02f, hipsPosition.z);
        Quaternion facing = Quaternion.LookRotation(faceUp ? -headDir.normalized : headDir.normalized, Vector3.up);

        getUp.CaptureStanding();
        rb.linearVelocity = Vector3.zero;
        rb.position = destination;
        rb.rotation = facing;
        transform.SetPositionAndRotation(destination, facing);

        // Put our model in the lying pose, then get up from it
        ApplyPose(targetPose, model);
        hips.SetPositionAndRotation(hipsPosition, hipsRotation);

        fps.inputLocked = true;
        fps.ResetLook();
        eyes.Play();
        getUp.Play(faceUp, () =>
        {
            fps.inputLocked = false;
            fps.cameraHolder.localPosition = cameraRest;
        });
    }

    void LateUpdate()
    {
        if (!getUp.IsPlaying)
            return;

        // Camera rides from the head on the floor up to normal eye height as the body stands
        float t = Mathf.SmoothStep(0f, 1f, getUp.Progress);
        Vector3 eye = transform.TransformPoint(cameraRest);
        fps.cameraHolder.position = Vector3.Lerp(head.position + transform.forward * 0.1f, eye, t);
        fps.cameraHolder.localRotation = Quaternion.identity;
    }

    // Front of the body = cross(left-to-right hip, hips-to-head); pointing up means lying on the back
    static bool IsFaceUp(Animator animator)
    {
        Vector3 right = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg).position - animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position;
        Vector3 up = animator.GetBoneTransform(HumanBodyBones.Head).position - animator.GetBoneTransform(HumanBodyBones.Hips).position;
        return Vector3.Cross(right, up).y > 0f;
    }

    // Both bodies come from the same FBX, so bones match by name
    static Dictionary<string, (Vector3 position, Quaternion rotation)> CapturePose(Transform root)
    {
        var pose = new Dictionary<string, (Vector3, Quaternion)>();
        foreach (var bone in root.GetComponentsInChildren<Transform>())
            if (bone != root)
                pose[bone.name] = (bone.localPosition, bone.localRotation);
        return pose;
    }

    static void ApplyPose(Dictionary<string, (Vector3 position, Quaternion rotation)> pose, Transform root)
    {
        foreach (var bone in root.GetComponentsInChildren<Transform>())
            if (bone != root && pose.TryGetValue(bone.name, out var p))
                bone.SetLocalPositionAndRotation(p.position, p.rotation);
    }

    // Swap the clone's materials for a glowing one while it's in range
    void SetHighlight(CloneRagdoll target)
    {
        if (target == highlighted)
            return;

        if (highlightedRenderers != null)
        {
            for (int i = 0; i < highlightedRenderers.Length; i++)
                if (highlightedRenderers[i] != null)
                    highlightedRenderers[i].sharedMaterials = originalMaterials[i];
        }

        highlighted = target;
        highlightedRenderers = null;
        if (target == null)
            return;

        highlightedRenderers = target.Animator.GetComponentsInChildren<Renderer>();
        originalMaterials = new Material[highlightedRenderers.Length][];
        for (int i = 0; i < highlightedRenderers.Length; i++)
        {
            originalMaterials[i] = highlightedRenderers[i].sharedMaterials;
            var glowing = new Material[originalMaterials[i].Length];
            for (int m = 0; m < glowing.Length; m++)
                glowing[m] = highlightMaterial;
            highlightedRenderers[i].sharedMaterials = glowing;
        }
    }

    Material CreateHighlightMaterial()
    {
        var shader = Shader.Find("HDRP/Lit");
        var material = new Material(shader != null ? shader : Shader.Find("Standard"));
        material.SetColor("_BaseColor", new Color(1f, 0.85f, 0.35f));
        material.SetColor("_EmissiveColor", highlightColor * highlightIntensity);
        material.SetColor("_EmissionColor", highlightColor);
        if (shader != null)
            HDMaterial.ValidateMaterial(material);
        return material;
    }

    void OnGUI()
    {
        if (highlighted == null)
            return;

        if (style == null)
            style = new GUIStyle(GUI.skin.label) { fontSize = 26, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };

        // Just above PlayerInteract's prompt line so both can show
        var rect = new Rect(0f, Screen.height * 0.65f, Screen.width, 50f);
        style.normal.textColor = new Color(0f, 0f, 0f, 0.8f);
        GUI.Label(new Rect(rect.x + 2f, rect.y + 2f, rect.width, rect.height), prompt, style);
        style.normal.textColor = Color.white;
        GUI.Label(rect, prompt, style);
    }
}
