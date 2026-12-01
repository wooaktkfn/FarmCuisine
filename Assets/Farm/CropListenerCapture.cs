using System;
using System.IO;
using System.Threading;
using UnityEngine;

namespace FarmCuisine
{
    // Taps only the running game's audio listener and replaces its hardware output with silence.
    public sealed class CropListenerCapture : MonoBehaviour
    {
        // Keep several seconds of listener blocks through a graphics or disk stall.
        // This buffer exists only during an explicit mix capture.
        const int QueueSize = 256;
        readonly object gate = new();
        float[][] pending;
        float[] drain;
        byte[] encoded;
        int read, write, count, frameLength, channels, rate;
        long samples;
        int dropped, blocks;
        float peak;
        bool accepting;
        BinaryWriter output;
        public bool Ready => Volatile.Read(ref blocks) > 0;

        public void Begin(string path)
        {
            rate = AudioSettings.outputSampleRate;
            AudioSettings.GetDSPBufferSize(out int frames, out _);
            int capacity = Mathf.Max(frames,1024) * 8;
            pending = new float[QueueSize][];
            for(int i=0;i<QueueSize;i++) pending[i]=new float[capacity];
            drain = new float[capacity];
            encoded = new byte[capacity * 2];
            string file = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            output = new BinaryWriter(File.Create(file));
            output.BaseStream.Position=44;
            lock(gate) accepting=true;
            Debug.Log($"CROP_AUDIO_CAPTURE_BEGIN samplerate={rate} DSP={frames} queue={QueueSize} listener=true hardware_muted=true clock=real");
        }

        void OnAudioFilterRead(float[] data, int channelCount)
        {
            lock(gate)
            {
                if(accepting)
                {
                    if(channels==0)
                    {
                        channels=channelCount;
                        frameLength=data.Length;
                    }
                    if(count==QueueSize || data.Length!=frameLength ||
                       channelCount!=channels || data.Length>drain.Length)
                    {
                        dropped++;
                    }
                    else
                    {
                        Array.Copy(data,pending[write],data.Length);
                        write=(write+1)%QueueSize;
                        count++;
                        Volatile.Write(ref blocks,blocks+1);
                    }
                }
            }
            Array.Clear(data,0,data.Length);
        }

        public void Pump()
        {
            if(output==null)return;
            while(true)
            {
                lock(gate)
                {
                    if(count==0)return;
                    Array.Copy(pending[read],drain,frameLength);
                    read=(read+1)%QueueSize;
                    count--;
                }
                for(int i=0;i<frameLength;i++)
                {
                    float value=drain[i];
                    peak=Mathf.Max(peak,Mathf.Abs(value));
                    int pcm=Mathf.RoundToInt(32767*Mathf.Clamp(value,-1,1));
                    encoded[2*i]=(byte)pcm;
                    encoded[2*i+1]=(byte)(pcm>>8);
                }
                output.Write(encoded,0,frameLength*2);
                samples+=frameLength;
            }
        }

        public void Finish()
        {
            if(output==null)return;
            lock(gate) accepting=false;
            Pump();
            int pcmBytes = checked((int)(samples*2));
            int frameSize = Math.Max(1,channels)*2;
            output.Seek(0,SeekOrigin.Begin);
            output.Write(0x46464952);  // RIFF
            output.Write(pcmBytes+36);
            output.Write(0x45564157);  // WAVE
            output.Write(0x20746D66);  // fmt
            output.Write(16);
            output.Write((short)1);
            output.Write((short)Math.Max(1,channels));
            output.Write(rate);
            output.Write(rate*frameSize);
            output.Write((short)frameSize);
            output.Write((short)16);
            output.Write(0x61746164);  // data
            output.Write(pcmBytes);
            output.Dispose();
            output=null;
            Debug.Log($"CROP_AUDIO_CAPTURE_END blocks={blocks} samples={samples} seconds={2d*samples/frameSize/rate:F3} peak={peak:F5} dropped={dropped}");
        }

        void OnDestroy()=>Finish();
    }
}
