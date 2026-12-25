// Import settings for the baked audio (Task 11, Tools/bake/pages/audio.js → Resources/Audio):
//   Sfx/   Decompress On Load, Vorbis quality 0.7 — short clips, started many times a second, must not stream
//   Music/ Streaming, Vorbis quality 0.5 — long stereo songs, one or two playing at a time
//   Android override: 32 kHz, Vorbis 0.35 (music) / 0.5 (sfx) to keep the APK under the 150 MB budget
// Applied on every (re)import, so a fresh bake comes in right without touching the inspector.
using UnityEditor;
using UnityEngine;

namespace Inkwave.EditorTools
{
    public class AudioImport : AssetPostprocessor
    {
        public override uint GetVersion() => 2;   // bump to reimport the folder after a settings change

        void OnPreprocessAudio()
        {
            string p = assetPath.Replace('\\', '/');
            if (!p.StartsWith("Assets/_Game/Resources/Audio/")) return;
            var imp = (AudioImporter)assetImporter;
            bool music = p.Contains("/Audio/Music/");
            var s = imp.defaultSampleSettings;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = music ? 0.5f : 0.7f;
            s.loadType = music ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
            s.preloadAudioData = !music;
            s.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            imp.defaultSampleSettings = s;
            imp.forceToMono = !music;
            imp.loadInBackground = music;
            // Android (APK budget 150 MB, phone speakers): 32 kHz and a lower Vorbis quality — music 0.35, sfx 0.5
            var a = s;
            a.sampleRateSetting = AudioSampleRateSetting.OverrideSampleRate;
            a.sampleRateOverride = 32000;
            a.quality = music ? 0.35f : 0.5f;
            imp.SetOverrideSampleSettings(BuildTargetGroup.Android, a);
        }
    }
}
