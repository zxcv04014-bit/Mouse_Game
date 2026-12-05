#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace CerberusBoss.EditorTools
{
    /// <summary>
    /// Tools > Cerberus Boss > 5: builds (or refreshes) Assets/CerberusBoss/Resources/CerberusBossSounds.asset.
    /// Each slot takes the clip named CERB_* from Assets/CerberusBoss/Audio/Picked first (sounds chosen by hand,
    /// e.g. from a CC0 pack, renamed to the same name), otherwise from Audio/Synth (made by Audio/Tools/synth_cerberus.py).
    /// Also sets sensible import settings (music streamed, loops compressed in memory, short sounds decompressed).
    /// No scene changes.
    /// </summary>
    public static class CerberusSoundSetup
    {
        private const string Root = "Assets/CerberusBoss";
        private const string AssetPath = Root + "/Resources/CerberusBossSounds.asset";
        private static readonly string[] Folders = { Root + "/Audio/Picked", Root + "/Audio/Synth" };

        [MenuItem("Tools/Cerberus Boss/5. Build Sound Set (boss fight sounds)")]
        public static void Build()
        {
            if (!AssetDatabase.IsValidFolder(Root + "/Resources")) AssetDatabase.CreateFolder(Root, "Resources");
            var set = AssetDatabase.LoadAssetAtPath<CerberusBossSounds>(AssetPath);
            bool created = !set;
            if (created) { set = ScriptableObject.CreateInstance<CerberusBossSounds>(); AssetDatabase.CreateAsset(set, AssetPath); }

            var missing = new List<string>();
            set.roar = One("CERB_Roar", missing);
            set.flinch = One("CERB_Flinch", missing);
            set.death = One("CERB_Death", missing);
            set.biteWindup = One("CERB_BiteWindup", missing);
            set.biteSnap = One("CERB_BiteSnap", missing);
            set.steps = Many("CERB_Step_", missing);
            set.collapse = One("CERB_Collapse", missing);
            set.hitSword = Many("CERB_HitSword_", missing);
            set.hitHeavy = One("CERB_HitHeavy", missing);
            set.hitCrit = One("CERB_HitCrit", missing);
            set.winchClick = Many("CERB_WinchClick_", missing);
            set.winchLock = One("CERB_WinchLock", missing);
            set.chainTaut = One("CERB_ChainTaut", missing);
            set.chainDrag = One("CERB_ChainDrag", missing, Kind.Loop);
            set.chainStrain = One("CERB_ChainStrain", missing, Kind.Loop);
            set.chainCatch = One("CERB_ChainCatch", missing);
            set.shockwave = One("CERB_Shockwave", missing);
            set.fireLoop = One("CERB_FireLoop", missing, Kind.Loop);
            set.fireWhoosh = One("CERB_FireWhoosh", missing);
            set.bossMusic = One("CERB_BossMusic", missing, Kind.Music);
            set.alertSting = One("CERB_AlertSting", missing);
            set.wipeSting = One("CERB_WipeSting", missing);
            set.victorySting = One("CERB_VictorySting", missing);
            set.photoShutter = One("CERB_PhotoShutter", missing);

            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssets();
            Selection.activeObject = set;
            Debug.Log("[Cerberus] sound set " + (created ? "created" : "updated") + ": " + AssetPath +
                      (missing.Count > 0 ? "  (missing: " + string.Join(", ", missing) + ")" : "  (all slots filled)"), set);
        }

        private enum Kind { Short, Loop, Music }

        private static AudioClip One(string name, List<string> missing, Kind kind = Kind.Short)
        {
            foreach (var folder in Folders)
            {
                if (!AssetDatabase.IsValidFolder(folder)) continue;
                foreach (var guid in AssetDatabase.FindAssets(name + " t:AudioClip", new[] { folder }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (Path.GetFileNameWithoutExtension(path) != name) continue;
                    Import(path, kind);
                    return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                }
            }
            missing.Add(name);
            return null;
        }

        // CERB_Step_1, CERB_Step_2, ... from the first folder that has any.
        private static AudioClip[] Many(string prefix, List<string> missing)
        {
            foreach (var folder in Folders)
            {
                if (!AssetDatabase.IsValidFolder(folder)) continue;
                var list = new List<AudioClip>();
                var paths = new List<string>();
                foreach (var guid in AssetDatabase.FindAssets(prefix + " t:AudioClip", new[] { folder }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (Path.GetFileNameWithoutExtension(path).StartsWith(prefix)) paths.Add(path);
                }
                paths.Sort(System.StringComparer.Ordinal);
                foreach (var path in paths) { Import(path, Kind.Short); list.Add(AssetDatabase.LoadAssetAtPath<AudioClip>(path)); }
                if (list.Count > 0) return list.ToArray();
            }
            missing.Add(prefix + "*");
            return new AudioClip[0];
        }

        private static void Import(string path, Kind kind)
        {
            if (!(AssetImporter.GetAtPath(path) is AudioImporter imp)) return;
            var s = imp.defaultSampleSettings;
            var want = s;
            switch (kind)
            {
                case Kind.Music: want.loadType = AudioClipLoadType.Streaming; want.compressionFormat = AudioCompressionFormat.Vorbis; want.quality = .7f; break;
                case Kind.Loop: want.loadType = AudioClipLoadType.CompressedInMemory; want.compressionFormat = AudioCompressionFormat.Vorbis; want.quality = .6f; break;
                default: want.loadType = AudioClipLoadType.DecompressOnLoad; want.compressionFormat = AudioCompressionFormat.ADPCM; break;
            }
            bool background = kind == Kind.Music;
            if (want.loadType == s.loadType && want.compressionFormat == s.compressionFormat && Mathf.Approximately(want.quality, s.quality) &&
                imp.loadInBackground == background) return;
            imp.defaultSampleSettings = want;
            imp.loadInBackground = background;
            imp.SaveAndReimport();
        }
    }
}
#endif
