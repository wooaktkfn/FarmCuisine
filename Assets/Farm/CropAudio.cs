using System;
using System.Collections.Generic;
using UnityEngine;

namespace FarmCuisine
{
    public sealed class CropAudio : MonoBehaviour
    {
        const string BaseAudio = "Crop07/Audio/";
        const string NewAudio = "Crop08/Audio/";
        const int GeneralCount = 10;
        const int VoiceCount = 12;
        static readonly string[] AttackCues={"attack_potato","attack_carrot","attack_wheat","attack_pepper"};

        sealed class Cue
        {
            public AudioClip[] clips;
            public float interval, gain;
            public int priority, count, intervalBlocked, voicesBlocked;
            public double last = double.NegativeInfinity;
        }

        readonly Dictionary<string, Cue> cues = new();
        readonly AudioSource[] voices = new AudioSource[VoiceCount];
        readonly float[] voiceGains = new float[VoiceCount];
        readonly int[] voicePriorities = new int[VoiceCount];
        readonly System.Random variation = new(7007);
        AudioSource calm, surge;
        float master = .88f, sfx = .78f, music = .36f;
        float tension, targetTension, duck;
        bool muted, silentCapture, captureRequested, musicStarted, captureFinished;
        CropListenerCapture capture;
        Transform listenerPosition;

        public float Master
        {
            get => master;
            set { master = Mathf.Clamp01(value); ApplyLevels(); }
        }
        public float Sfx
        {
            get => sfx;
            set { sfx = Mathf.Clamp01(value); ApplyLevels(); }
        }
        public float Music
        {
            get => music;
            set { music = Mathf.Clamp01(value); ApplyLevels(); }
        }
        public bool Muted
        {
            get => muted;
            set { muted = value; ApplyLevels(); }
        }

        void Awake()
        {
            AudioListener listener=FindFirstObjectByType<AudioListener>();
            if(listener==null)listener=gameObject.AddComponent<AudioListener>();
            listenerPosition=listener.transform;
            string[] args=Environment.GetCommandLineArgs();
            int at=Array.IndexOf(args,"-cropAudioRealtime");
            captureRequested=at>=0 && at+1<args.Length;
            if(captureRequested)
            {
                capture=listener.gameObject.AddComponent<CropListenerCapture>();
                capture.Begin(args[at+1]);
            }
            else if(Array.IndexOf(args,"-cropCapture")>=0 || Array.IndexOf(args,"-cropAudio")>=0)
            {
                silentCapture=true;
                Debug.Log("CROP_AUDIO_CAPTURE_SKIPPED hardware muted; realtime WAV capture not requested");
            }
            for(int i = 0; i < voices.Length; i++) voices[i] = NewSource();
            calm = NewSource();
            surge = NewSource();
            calm.loop = surge.loop = true;
            calm.clip = Resources.Load<AudioClip>(NewAudio + "calm");
            surge.clip = Resources.Load<AudioClip>(NewAudio + "surge");
            calm.priority = surge.priority = 64;
            ApplyLevels();

            Register("start", .15f, .68f, 2);
            Register("select", .095f, .27f, 0);
            Register("plant", .048f, .69f, 1);
            Register("reject", .20f, .44f, 1);
            Register("grow2", .07f, .70f, 1);
            Register("grow3", .09f, .81f, 1);
            Register("harvest", .13f, .43f, 0);
            Register("spawn", .10f, .40f, 0);
            Register("melee", .075f, .43f, 0);
            Register("ranged", .074f, .52f, 0);
            Register("splash", .12f, .61f, 1);
            Register("hit", .095f, .30f, 0);
            Register("wood", .095f, .32f, 0);
            Register("shell", .092f, .37f, 0);
            Register("death", .10f, .41f, 0);
            Register("reward", .13f, .49f, 1);
            Register("base", .44f, .84f, 3);
            Register("wave", .55f, .78f, 2);
            Register("boss", .76f, .90f, 3);
            Register("victory", .55f, .87f, 3);
            Register("defeat", .55f, .87f, 3);
            Register("ui", .10f, .43f, 1);
            Register("whiff", .12f, .25f, 0);
            Register("shield", .12f, .62f, 1, NewAudio);
            Register("charge", .12f, .56f, 1, NewAudio);
            Register("pierce", .10f, .57f, 1, NewAudio);
            Register("burn", .18f, .39f, 0, NewAudio);
            Register("replace", .16f, .71f, 2, NewAudio);
            Register("unlock", .35f, .71f, 2, NewAudio);
            Register("hold", .12f, .48f, 1, NewAudio);
            Register("priority", .14f, .51f, 1, NewAudio);
            Register("impact", .09f, .35f, 0, NewAudio);
            Register("ward_start", .15f, .73f, 2, NewAudio, "shield");
            Register("sell", .16f, .63f, 1, NewAudio, "replace");
            Register("cancel", .18f, .23f, 0, BaseAudio, "reject");
            Register(AttackCues[0], .114f, .44f, 0);
            Register(AttackCues[1], .114f, .43f, 0);
            Register(AttackCues[2], .115f, .45f, 0);
            Register(AttackCues[3], .145f, .55f, 1);

            Debug.Log($"CROP_AUDIO_READY cues={cues.Count} voices={VoiceCount} music={calm.clip!=null && surge.clip!=null} engine={AudioSettings.outputSampleRate}/{AudioSettings.speakerMode} routing=Master+BGM+SFX loop={calm.clip?.length:F2}s");
        }

        void Start()
        {
            if(calm.clip == null || surge.clip == null)
            {
                Debug.LogWarning("CROP_AUDIO_MISSING music layers");
                return;
            }
            TryStartMusic();
        }

        void TryStartMusic()
        {
            if(musicStarted || calm.clip==null || surge.clip==null) return;
            if(captureRequested && (capture==null || !capture.Ready)) return;
            musicStarted=true;
            double when = AudioSettings.dspTime + .075;
            calm.PlayScheduled(when);
            surge.PlayScheduled(when);
        }

        AudioSource NewSource()
        {
            var source = gameObject.AddComponent<AudioSource>();
            source.spatialBlend = 0;
            source.playOnAwake = false;
            source.dopplerLevel = 0;
            return source;
        }

        void Register(string name, float interval, float gain, int priority, string path=BaseAudio, string clipName=null)
        {
            clipName ??= name;
            var takes = new[]
            {
                Resources.Load<AudioClip>(path + clipName + "_0"),
                Resources.Load<AudioClip>(path + clipName + "_1")
            };
            if(takes[0] == null || takes[1] == null)
            {
                Debug.LogWarning("CROP_AUDIO_MISSING " + name);
                return;
            }
            cues.Add(name, new Cue { clips=takes, interval=interval, gain=gain, priority=priority });
        }

        public void PlayAttack(BattleCue cue)
        {
            if(cue.Key!="attack_release" || (uint)cue.Kind>=12)return;
            int tier=cue.Kind%3;
            Play(AttackCues[cue.Kind/3],cue.Origin,1-.075f*tier,.88f+.06f*tier);
        }

        public void Play(string key,Vector2? world=null) => Play(key,world,1,1);

        void Play(string key,Vector2? world,float pitch,float gain)
        {
            if(captureRequested && (capture==null || !capture.Ready)) return;
            if(!cues.TryGetValue(key, out var cue)) return;
            double now = Time.captureFramerate > 0
                ? (double)Time.frameCount / Time.captureFramerate : Time.unscaledTimeAsDouble;
            if(now - cue.last < cue.interval){cue.intervalBlocked++;return;}

            int slot = FindVoice(cue.priority);
            if(slot < 0){cue.voicesBlocked++;return;}
            AudioSource source = voices[slot];
            source.Stop();
            source.clip = cue.clips[variation.Next(cue.clips.Length)];
            source.pitch = pitch*(float)(.975 + variation.NextDouble() * .05);
            source.priority = 128 - 24 * cue.priority;
            Vector2 delta=world.HasValue && listenerPosition!=null?world.Value-(Vector2)listenerPosition.position:Vector2.zero;
            bool positional=world.HasValue && cue.priority<2;
            source.panStereo=positional?Mathf.Clamp(delta.x/25,-.58f,.58f):0;
            float distanceGain=positional?Mathf.Lerp(1,.56f,Mathf.InverseLerp(9,30,delta.magnitude)):1;
            voiceGains[slot] = cue.gain*gain*distanceGain;
            voicePriorities[slot] = cue.priority;
            if(cue.priority >= 2) duck = .48f;
            ApplyLevels();
            source.Play();
            cue.last = now;
            cue.count++;
            if(cue.count == 1)
                Debug.Log($"CROP_AUDIO_EVENT key={key} clip={source.clip.name} priority={cue.priority} t={now:F3} gain={voiceGains[slot]:F2} pan={source.panStereo:F2}");
        }

        int FindVoice(int priority)
        {
            if(priority >= 2)
                for(int i = GeneralCount; i < VoiceCount; i++)
                    if(!voices[i].isPlaying) return i;

            for(int i = 0; i < GeneralCount; i++)
                if(!voices[i].isPlaying) return i;
            int replace = -1;
            for(int i = 0; i < VoiceCount; i++)
            {
                if(voicePriorities[i] >= priority) continue;
                if(replace < 0 || voicePriorities[i] < voicePriorities[replace])
                    replace = i;
            }
            return replace;
        }

        void ApplyLevels()
        {
            float mix = muted || silentCapture ? 0 : master;
            for(int i = 0; i < voices.Length; i++)
                if(voices[i] != null) voices[i].volume = mix * sfx * voiceGains[i];
            if(calm != null) calm.volume = mix * music * (.88f - .32f * tension) * (1 - duck);
            if(surge != null) surge.volume = mix * music * tension * .76f * (1 - duck);
        }

        public void SetTension(float value) => targetTension = Mathf.Clamp01(value);

        public void StopEffects()
        {
            foreach(var source in voices)
                if(source != null) source.Stop();
            foreach(var cue in cues.Values)
                cue.last = double.NegativeInfinity;
            tension = targetTension = 0;
            duck = 0;
            ApplyLevels();
        }

        void Update()
        {
            tension = Mathf.MoveTowards(tension, targetTension, Time.unscaledDeltaTime * .75f);
            duck = Mathf.MoveTowards(duck, 0, Time.unscaledDeltaTime * .80f);
            ApplyLevels();
        }

        void LateUpdate()
        {
            TryStartMusic();
            CaptureFrame();
        }

        public void CaptureFrame()
        {
            if(capture!=null)capture.Pump();
        }

        public void FinishCapture()
        {
            if(captureFinished)return;
            captureFinished=true;
            if(capture!=null)capture.Finish();
            foreach(var cue in cues)
                Debug.Log($"CROP_AUDIO_COUNT key={cue.Key} played={cue.Value.count} interval_blocked={cue.Value.intervalBlocked} voices_blocked={cue.Value.voicesBlocked}");
        }

        void OnDestroy() => FinishCapture();
    }
}
