using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace CerberusBoss
{
    /// <summary>One mouse's part in the Cerberus fight (counted by the server, all attempts together).</summary>
    public struct CerberusPlayerRecord : INetworkSerializable
    {
        public ulong clientId;
        public byte color;          // MouseScarf.ScarfColor: 0 red, 1 blue, 2 yellow, 3 custom
        public int damage;
        public int headHits;
        public float winchSeconds;
        public int locks;
        public int faints;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref clientId); s.SerializeValue(ref color); s.SerializeValue(ref damage); s.SerializeValue(ref headHits);
            s.SerializeValue(ref winchSeconds); s.SerializeValue(ref locks); s.SerializeValue(ref faints);
        }
    }

    /// <summary>
    /// The whole fight, sent to everyone when Cerberus falls; the ending shows it as the rescue record
    /// (team line, one card per mouse with a title) and lists the mice in the credits.
    /// </summary>
    public struct CerberusRunRecord : INetworkSerializable
    {
        public float fightSeconds;
        public int wipes, binds, faintsUsed, maxFaints;
        public CerberusPlayerRecord[] players;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref fightSeconds); s.SerializeValue(ref wipes); s.SerializeValue(ref binds);
            s.SerializeValue(ref faintsUsed); s.SerializeValue(ref maxFaints);
            int n = players != null ? players.Length : 0;
            s.SerializeValue(ref n);
            if (s.IsReader) { n = Mathf.Clamp(n, 0, 64); players = new CerberusPlayerRecord[n]; }
            for (int i = 0; i < n; i++) players[i].NetworkSerialize(s);
        }

        // ---------------- display helpers ----------------
        public static readonly string[] ColorNames = { "빨간 목도리 쥐", "파란 목도리 쥐", "노란 목도리 쥐", "목도리 쥐" };
        public static readonly Color[] Colors =
        {
            new Color(.85f, .08f, .11f), new Color(.08f, .31f, .8f), new Color(.97f, .67f, .08f), new Color(.8f, .12f, .14f)
        };

        public static string NameOf(CerberusPlayerRecord p) => ColorNames[Mathf.Clamp(p.color, 0, ColorNames.Length - 1)];
        public static Color ColorOf(CerberusPlayerRecord p) => Colors[Mathf.Clamp(p.color, 0, Colors.Length - 1)];

        public static string FormatTime(float seconds)
        {
            int s = Mathf.Max(0, Mathf.RoundToInt(seconds));
            return (s / 60) + ":" + (s % 60).ToString("00");
        }

        private static readonly string[] AwardTitles = { "케르베로스 사냥꾼", "약점 저격수", "사슬 장인", "불굴의 쥐" };
        private static readonly string[] AwardReasons = { "가장 많은 피해를 줌", "머리를 가장 많이 공격함", "윈치를 가장 오래 감음", "한 번도 쓰러지지 않음" };
        private const string FallbackTitle = "든든한 동료", FallbackReason = "끝까지 함께 싸움";

        /// <summary>
        /// One title per mouse, like the awards at the end of a party game: the titles are handed out in order,
        /// each to the best mouse that has none yet (it has to have done the thing at all); the rest are "든든한 동료".
        /// Same input = same titles on every client.
        /// </summary>
        public static void Titles(CerberusPlayerRecord[] players, out string[] titles, out string[] reasons)
        {
            int n = players != null ? players.Length : 0;
            titles = new string[n]; reasons = new string[n];
            if (n == 0) return;
            for (int award = 0; award < AwardTitles.Length; award++)
            {
                int best = -1; float bestValue = 0f;
                for (int i = 0; i < n; i++)
                {
                    if (titles[i] != null) continue;
                    float v = Score(players[i], award);
                    if (v > bestValue || (v > 0f && Mathf.Approximately(v, bestValue) && best >= 0 && players[i].damage > players[best].damage))
                    { best = i; bestValue = v; }
                }
                if (best >= 0) { titles[best] = AwardTitles[award]; reasons[best] = AwardReasons[award]; }
            }
            for (int i = 0; i < n; i++)
                if (titles[i] == null) { titles[i] = FallbackTitle; reasons[i] = FallbackReason; }
        }

        private static float Score(CerberusPlayerRecord p, int award)
        {
            switch (award)
            {
                case 0: return p.damage;
                case 1: return p.headHits;
                case 2: return p.winchSeconds >= 1f ? p.winchSeconds : 0f;
                default: return p.faints == 0 && (p.damage > 0 || p.winchSeconds >= 1f) ? 1f : 0f;
            }
        }

        /// <summary>Players in a stable order (by scarf colour, then client id), so every screen lists them the same way.</summary>
        public static CerberusPlayerRecord[] Sorted(CerberusPlayerRecord[] players)
        {
            var list = new List<CerberusPlayerRecord>(players ?? new CerberusPlayerRecord[0]);
            list.Sort((a, b) => a.color != b.color ? a.color.CompareTo(b.color) : a.clientId.CompareTo(b.clientId));
            return list.ToArray();
        }
    }
}
