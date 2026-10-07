using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.HighDefinition;

// Hop into a collapsed clone with F: aim the crosshair at one at any distance (even through a wall,
// where clones show as silhouettes), or just stand next to one. The target lights up and a prompt shows.
// On hop: the body you leave drops as a ragdoll (keeping your momentum) and becomes the clone;
// you take over the other body, which plays a get-up animation before control returns.
// Runs after GetUpAnimator so the camera follows the final head position each frame.
[DefaultExecutionOrder(100)]
[RequireComponent(typeof(FPSController))]
public class CloneHop : MonoBehaviour
{
    public GameObject clonePrefab;
    [Tooltip("Standing this close to a collapsed clone targets it without aiming.")]
    public float hopRange = 3.5f;
    public string prompt = "Press F to swap into the clone";

    [Header("Hop From Afar")]
    [Tooltip("Furthest a clone can be to hop into it by aiming at it.")]
    public float maxHopDistance = 40f;
    [Tooltip("How close to the crosshair (degrees) a clone must be to count as aimed at.")]
    [Range(1f, 15f)] public float aimAngle = 5f;
    [Tooltip("Aim at clones behind walls too (they show as silhouettes).")]
    public bool throughWalls = true;

    [Header("Silhouettes")]
    public bool showSilhouettes = true;
    public Color silhouetteColor = new Color(0.3f, 0.9f, 1f, 0.45f);
    public Color targetSilhouetteColor = new Color(1f, 0.8f, 0.3f, 0.7f);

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

    private PlayerCarry carry;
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

        carry = GetComponent<PlayerCarry>();
        if (GetComponent<Crosshair>() == null)
            gameObject.AddComponent<Crosshair>();
        CloneSilhouette.Configure(silhouetteColor, targetSilhouetteColor);
    }

    void Update()
    {
        // New clones (from the device, or a body you just left) get their see-through outline
        if (showSilhouettes)
            foreach (var clone in CloneRagdoll.All)
                if (clone.GetComponent<CloneSilhouette>() == null)
                    clone.gameObject.AddComponent<CloneSilhouette>();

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

    // The collapsed clone closest to the crosshair, else the nearest one within arm's reach
    CloneRagdoll FindCandidate()
    {
        Transform view = fps.cameraHolder;
        CloneRagdoll best = null;
        float bestAngle = aimAngle;
        foreach (var clone in CloneRagdoll.All)
        {
            if (!clone.IsRagdolled)
                continue;
            Vector3 toClone = (clone.Hips != null ? clone.Hips.position : clone.transform.position) - view.position;
            float distance = toClone.magnitude;
            if (distance > maxHopDistance)
                continue;
            float angle = Vector3.Angle(view.forward, toClone);
            if (angle >= bestAngle)
                continue;
            if (!throughWalls && Blocked(view.position, toClone, distance, clone))
                continue;
            bestAngle = angle;
            best = clone;
        }

        // Looking down at a body by your feet is awkward (look limits), so being close is enough
        return best != null ? best : CloneRagdoll.Nearest(transform.position, hopRange, true);
    }

    // Something other than the clone itself between the camera and the clone
    bool Blocked(Vector3 from, Vector3 toClone, float distance, CloneRagdoll clone)
    {
        if (!Physics.Raycast(from, toClone, out RaycastHit hit, distance, ~0, QueryTriggerInteraction.Ignore))
            return false;
        return hit.collider.GetComponentInParent<CloneRagdoll>() != clone;
    }

    void Hop(CloneRagdoll target)
    {
        SetHighlight(null);
        // The body you leave lets go of whatever it was carrying
        if (carry != null)
            carry.Drop();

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
        // The controller shortens its capsule for stairs, so ask it where the feet are
        Vector3 destination = new Vector3(hipsPosition.x, groundY + fps.PivotAboveFeet + 0.02f, hipsPosition.z);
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

        if (highlighted != null && highlighted.TryGetComponent(out CloneSilhouette oldSilhouette))
            oldSilhouette.SetTargeted(false);

        highlighted = target;
        highlightedRenderers = null;
        if (target == null)
            return;

        // The see-through outline turns gold too, so the target reads behind walls
        if (target.TryGetComponent(out CloneSilhouette silhouette))
            silhouette.SetTargeted(true);

        highlightedRenderers = target.Animator.GetComponentsInChildren<Renderer>();
        originalMaterials = new Material[highlightedRenderers.Length][];
        for (int i = 0; i < highlightedRenderers.Length; i++)
        {
            originalMaterials[i] = highlightedRenderers[i].sharedMaterials;
            var glowing = new Material[originalMaterials[i].Length];
            for (int m = 0; m < glowing.Length; m++)
                glowing[m] = CloneSilhouette.IsSilhouette(originalMaterials[i][m]) ? originalMaterials[i][m] : highlightMaterial;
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

        // Distance for far hops, so you know it's the one over there
        float distance = Vector3.Distance(transform.position, highlighted.Hips != null ? highlighted.Hips.position : highlighted.transform.position);
        string text = distance > hopRange ? $"{prompt} ({distance:0} m)" : prompt;

        // Just above PlayerInteract's prompt line so both can show
        var rect = new Rect(0f, Screen.height * 0.65f, Screen.width, 50f);
        style.normal.textColor = new Color(0f, 0f, 0f, 0.8f);
        GUI.Label(new Rect(rect.x + 2f, rect.y + 2f, rect.width, rect.height), text, style);
        style.normal.textColor = Color.white;
        GUI.Label(rect, text, style);
    }
}
