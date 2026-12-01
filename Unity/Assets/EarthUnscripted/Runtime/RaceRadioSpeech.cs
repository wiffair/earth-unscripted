using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace EarthUnscripted
{
    public enum RaceRadioSpeaker { Engineer, Driver }
    public enum RaceRadioVoice { Male, Female }

    /// <summary>Local speech synthesis, independent of engineering decisions.
    /// macOS uses the installed system voices via a directly owned say process
    /// with text on stdin, never a shell. WAV synthesis/decoding runs off-thread;
    /// Unity AudioClip creation/playback stays on the main thread. Muting drops
    /// queued audio without dropping decisions, learning or message history.
    /// Windows uses installed SAPI voices; Linux uses eSpeak NG.</summary>
    public sealed class RaceRadioSpeech : MonoBehaviour
    {
        const long CacheBudgetBytes = 100L * 1024 * 1024;
        const int SpeechTimeoutMilliseconds = 30000;
        sealed class Request { public string Text; public RaceRadioSpeaker Speaker; public RaceRadioVoice Voice; public RaceSpeechPlatform Platform; public int Epoch; }
        sealed class Pcm { public float[] Samples; public int Rate, Epoch;public RaceRadioVoice Voice; }
        readonly Queue<Request> pending = new Queue<Request>();
        readonly object processLock = new object();
        Process ownedProcess;
        AudioSource source;
        AudioClip currentClip;
        Task<Pcm> generating;
        Pcm ready;
        int epoch;
        bool audible, closing, supported;
        float requestedVolume;
        string cacheRoot;
        RaceSpeechPlatform platform;
        public string Issue { get; private set; }
        public static float EngineDuck { get; private set; } = 1;
        public int PlayedClips {get;private set;}
        public int PlayedMale {get;private set;}
        public int PlayedFemale {get;private set;}
        public int LastSampleCount {get;private set;}
        public bool Speaking => source && source.isPlaying;

        void Awake()
        {
            platform=Application.platform==RuntimePlatform.OSXPlayer||Application.platform==RuntimePlatform.OSXEditor?RaceSpeechPlatform.Mac
                :Application.platform==RuntimePlatform.WindowsPlayer||Application.platform==RuntimePlatform.WindowsEditor?RaceSpeechPlatform.Windows
                :Application.platform==RuntimePlatform.LinuxPlayer||Application.platform==RuntimePlatform.LinuxEditor?RaceSpeechPlatform.Linux:RaceSpeechPlatform.Unsupported;
            supported=platform!=RaceSpeechPlatform.Unsupported;
            cacheRoot = Path.Combine(PrivateBetaProductRoot.Active ? (string)PrivateBetaProductRoot.Describe()["root"] : Application.persistentDataPath, "RaceRadioSpeech");
            source = gameObject.AddComponent<AudioSource>(); source.spatialBlend = 0; source.playOnAwake = false; source.volume=0; source.ignoreListenerPause=true;
            gameObject.AddComponent<AudioHighPassFilter>().cutoffFrequency = 350;
            gameObject.AddComponent<AudioLowPassFilter>().cutoffFrequency = 3400;
        }
        public void SetAudible(bool enabled, float volume)
        {
            requestedVolume=enabled?Mathf.Clamp01(volume):0;
            if (audible == enabled) return;
            audible = enabled;
            if (!enabled) { epoch++; pending.Clear(); ready = null; }
        }
        public void Say(RaceRadioSpeaker speaker, RaceRadioVoice voice, string text)
        {
            if (!audible || !supported || string.IsNullOrWhiteSpace(text)) return;
            if (pending.Count >= 6) return; // Do not build a stale radio backlog.
            
            pending.Enqueue(new Request { Text = text.Length > 400 ? text.Substring(0, 400) : text, Voice = voice, Speaker=speaker, Platform=platform, Epoch = epoch });
        }
        void Update()
        {
            if (closing) return;
            source.volume=Mathf.MoveTowards(source.volume,requestedVolume,Time.unscaledDeltaTime*12);
            if(!audible&&source.volume<.001f)source.Stop();
            EngineDuck = Mathf.MoveTowards(EngineDuck, Speaking ? .60f : 1, Time.unscaledDeltaTime * 3);
            if (generating != null && generating.IsCompleted)
            {
                if (generating.IsFaulted) { _=generating.Exception; Issue = "Voice engine or selected voice unavailable; subtitles remain active."; }
                else if (!generating.IsCanceled && generating.Result.Epoch == epoch) ready = generating.Result;
                generating = null;
            }
            if (!audible) return;
            if (ready != null && !source.isPlaying)
            {
                if (currentClip) Destroy(currentClip);
                currentClip = AudioClip.Create("Race radio speech", ready.Samples.Length, 1, ready.Rate, false);
                currentClip.SetData(ready.Samples, 0); source.clip = currentClip; source.Play();PlayedClips++;if(ready.Voice==RaceRadioVoice.Male)PlayedMale++;else PlayedFemale++;LastSampleCount=ready.Samples.Length; ready = null;
            }
            if (generating == null && ready == null && pending.Count > 0)
            {
                var request = pending.Dequeue(); string root = cacheRoot;
                generating = Task.Run(() => Generate(root, request));
            }
        }
        static string QuoteArgument(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        Pcm Generate(string folder, Request request)
        {
            Directory.CreateDirectory(folder);
            string key;
            using (var hash = SHA256.Create()) key = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes("race-radio-pcm2|"+request.Platform+"|" + request.Voice + "|" + request.Text))).Replace("-", "").ToLowerInvariant();
            string target = Path.Combine(folder, key + ".wav");
            if (!File.Exists(target))
            {
                string temporary = Path.Combine(folder, key + "-" + Guid.NewGuid().ToString("N") + ".wav");
                try
                {
                    var info = RaceSpeechBackend.Command(request.Platform,request.Voice,temporary);
                    using (var process = new Process { StartInfo = info })
                    {
                        lock (processLock) { if (closing) throw new OperationCanceledException(); ownedProcess = process; process.Start(); }
                        // Small bounded messages avoid filling the stderr pipe.
                        var error = process.StandardError.ReadToEndAsync();
                        process.StandardInput.Write(request.Text); process.StandardInput.Close();
                        if (!process.WaitForExit(SpeechTimeoutMilliseconds)) { process.Kill(); throw new TimeoutException("Speech synthesis timeout"); }
                        _=error.GetAwaiter().GetResult();
                        if (process.ExitCode != 0) throw new InvalidOperationException("Installed speech voice is unavailable");
                        lock (processLock) ownedProcess = null;
                    }
                    Decode(File.ReadAllBytes(temporary), request.Epoch); // Refuse empty/invalid speech before caching.
                    if (!File.Exists(target)) File.Move(temporary, target);
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); lock (processLock) ownedProcess = null; }
            }
            var pcm = Decode(File.ReadAllBytes(target), request.Epoch);pcm.Voice=request.Voice;
            File.SetLastWriteTimeUtc(target, DateTime.UtcNow);
            var files = new DirectoryInfo(folder).GetFiles("*.wav");
            Array.Sort(files, (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
            long size = 0; foreach (var file in files) size += file.Length;
            foreach (var file in files) if (size > CacheBudgetBytes && file.FullName != target) { size -= file.Length; file.Delete(); }
            return pcm;
        }
        static Pcm Decode(byte[] bytes, int generation)
        {
            using (var reader = new BinaryReader(new MemoryStream(bytes)))
            {
                if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "RIFF") throw new InvalidDataException("Speech RIFF missing");
                reader.ReadInt32(); if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "WAVE") throw new InvalidDataException("Speech WAVE missing");
                int rate = 0, channels = 0, bits = 0; byte[] data = null;
                while (reader.BaseStream.Position + 8 <= bytes.Length)
                {
                    string name = Encoding.ASCII.GetString(reader.ReadBytes(4)); int count = reader.ReadInt32();
                    if (count < 0 || count > bytes.Length - reader.BaseStream.Position) throw new InvalidDataException("Speech chunk bounds");
                    long end = reader.BaseStream.Position + count;
                    if (name == "fmt ") { if (count < 16 || reader.ReadInt16() != 1) throw new InvalidDataException("Speech must be PCM"); channels = reader.ReadInt16(); rate = reader.ReadInt32(); reader.ReadInt32(); reader.ReadInt16(); bits = reader.ReadInt16(); }
                    if (name == "data") data = reader.ReadBytes(count);
                    reader.BaseStream.Position = end + (count & 1);
                }
                if (channels != 1 || bits != 16 || rate < 8000 || rate > 48000 || data == null || data.Length < 200 || data.Length > rate * 2 * 45)
                    throw new InvalidDataException("Speech format/duration invalid");
                var samples = new float[data.Length / 2]; int fade = Math.Min(samples.Length / 2, rate / 100);
                for (int index = 0; index < samples.Length; index++)
                {
                    float envelope = Math.Min(1, Math.Min(index, samples.Length - 1 - index) / (float)Math.Max(1, fade));
                    samples[index] = BitConverter.ToInt16(data, index * 2) / 32768f * envelope;
                }
                return new Pcm { Samples = samples, Rate = rate, Epoch = generation };
            }
        }
        void OnDestroy()
        {
            lock (processLock) { closing = true; try { if (ownedProcess != null && !ownedProcess.HasExited) ownedProcess.Kill(); } catch (InvalidOperationException) { } }
            if (currentClip) Destroy(currentClip); EngineDuck = 1;
        }
    }
}
