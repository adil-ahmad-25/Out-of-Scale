using UnityEngine;
using UnityEngine.InputSystem;

namespace OutOfScale
{
    public class SizeGun : MonoBehaviour
    {
        [Header("References")]
        public Camera playerCamera;
        public Transform shootPoint;
        public LineRenderer laserLine;

        [Header("Settings")]
        public float range = 100f;

        [Header("Sound (empty = default clip from Audio/Resources/Sfx)")]
        public AudioClip growSound;
        public AudioClip shrinkSound;
        public AudioClip beamLoop;

        private SfxPlayer sfx;
        // 0 idle, 1 growing, 2 shrinking
        private int beamMode;

        private ResizableObject currentTarget;

        private Vector3 currentHitPoint;

        private OutlineTarget currentOutline;

        void Start()
        {
            if (laserLine != null)
            {
                laserLine.enabled = false;
            }

            sfx = gameObject.AddComponent<SfxPlayer>();
            if (growSound == null) growSound = SfxPlayer.Load("gun_grow");
            if (shrinkSound == null) shrinkSound = SfxPlayer.Load("gun_shrink");
            if (beamLoop == null) beamLoop = SfxPlayer.Load("gun_beam_loop");
        }

        void Update()
        {
            if (PauseMenu.IsPaused) return;

            DetectTarget();

            bool usingLaser = false;
            int mode = 0;

            if (currentTarget != null)
            {
                if (Mouse.current.leftButton.isPressed)
                {
                    currentTarget.Grow();
                    UpdateLaser();
                    usingLaser = true;
                    mode = 1;
                }
                else if (Mouse.current.rightButton.isPressed)
                {
                    currentTarget.Shrink();
                    UpdateLaser();
                    usingLaser = true;
                    mode = 2;
                }
            }

            if (laserLine != null)
            {
                laserLine.enabled = usingLaser;
            }

            UpdateSound(mode);
        }

        // Magnify / shrink sting when the beam starts, then a beam hum pitched up or down while held
        void UpdateSound(int mode)
        {
            if (mode == beamMode)
                return;
            beamMode = mode;

            if (mode == 0)
            {
                sfx.Stop();
                return;
            }
            sfx.Play(mode == 1 ? growSound : shrinkSound);
            sfx.Loop(beamLoop, mode == 1 ? 1.15f : 0.8f);
        }

        void DetectTarget()
        {
            Ray ray = playerCamera.ViewportPointToRay(
                new Vector3(0.5f, 0.5f, 0f));

            int raycastMask =
                ~LayerMask.GetMask("ObjectBarrier", "Glass");

            if (Physics.Raycast(ray, out RaycastHit hit, range, raycastMask))
            {
                currentHitPoint = hit.point;

                ResizableObject resizable =
    hit.collider.GetComponent<ResizableObject>();

                if (resizable != null)
                {
                    if (currentTarget != resizable)
                    {
                        RemoveHighlight();

                        currentTarget = resizable;

                        currentOutline =
                            currentTarget.GetComponent<OutlineTarget>();

                        if (currentOutline != null)
                        {
                            currentOutline.ShowOutline();
                        }
                    }

                    return;
                }
            }

            RemoveHighlight();
        }

        void UpdateLaser()
        {
            if (laserLine == null || shootPoint == null)
                return;

            laserLine.SetPosition(0, shootPoint.position);
            laserLine.SetPosition(1, currentHitPoint);
        }

        void RemoveHighlight()
        {
            if (currentOutline != null)
            {
                currentOutline.HideOutline();
            }

            currentOutline = null;
            currentTarget = null;
        }
    }
}