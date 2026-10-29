using UnityEngine;

namespace OutOfScale
{
    // Sound for a held tool: one 2D source for one-shots, one for a loop that runs while a button is held.
    // Both follow the SFX volume slider. Clips live in Audio/Resources/Sfx.
    public class SfxPlayer : MonoBehaviour
    {
        private AudioSource once;
        private AudioSource loop;

        void Awake()
        {
            once = MakeSource("SFX One Shot", false, 0.8f);
            loop = MakeSource("SFX Loop", true, 0.35f);
        }

        AudioSource MakeSource(string name, bool looping, float volume)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = looping;
            source.spatialBlend = 0f;
            source.volume = volume;
            go.AddComponent<AudioChannel>();
            return source;
        }

        public void Play(AudioClip clip, float volume = 1f)
        {
            if (clip != null) once.PlayOneShot(clip, volume);
        }

        public void Loop(AudioClip clip, float pitch = 1f)
        {
            if (clip == null) return;
            loop.pitch = pitch;
            if (loop.clip != clip || !loop.isPlaying)
            {
                loop.clip = clip;
                loop.Play();
            }
        }

        public void Stop()
        {
            if (loop.isPlaying) loop.Stop();
        }

        public static AudioClip Load(string name) => Resources.Load<AudioClip>("Sfx/" + name);
    }
}
