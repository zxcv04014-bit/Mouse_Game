using System.Collections.Generic;
using System.Reflection;
using CerberusBossRoom;
using Unity.Netcode;
using UnityEngine;

namespace CerberusBoss
{
    // Healing cheese: arena pickups for the boss fight (like the healing items laid out in Monster Hunter / Zelda boss rooms).
    // A hurt mouse that walks over one gets hearts back; a mouse with full hearts leaves it for the others.
    // An eaten cheese grows back on the same spot: quickly the first time, slower each time that same cheese is eaten again
    // (20 s, 30 s, 40 s, then 50 s), so early mistakes are forgiven but a long fight cannot be won by eating.
    // While it grows a small cheese sits on the spot and swells, so everyone can see it coming back.
    // The server decides, every client sees it through one bit mask.
    public sealed partial class CerberusChainEncounter
    {
        [Header("Healing cheese (arena pickups)")]
        [SerializeField, Range(0, 6)] private int healPackCount = 4;
        [SerializeField, Tooltip("World positions. Empty = placed automatically around the arena, away from the winches and walls.")]
        private Vector3[] healPackSpots = new Vector3[0];
        [SerializeField, Min(1), Tooltip("Hearts given back (mice have 4).")] private int healAmount = 2;
        [SerializeField, Min(5f), Tooltip("Seconds until an eaten cheese grows back the first time.")] private float healRespawnSeconds = 20f;
        [SerializeField, Min(0f), Tooltip("Added each time the same cheese is eaten again.")] private float healRespawnStep = 10f;
        [SerializeField, Min(5f), Tooltip("Longest wait for one cheese.")] private float healRespawnMax = 50f;
        [SerializeField, Min(.3f)] private float healPickupRadius = 1.4f;

        private readonly NetworkVariable<byte> healTaken = new NetworkVariable<byte>();
        private readonly float[] healBackAt = new float[8];
        private readonly int[] healEaten = new int[8];
        private readonly float[] healGrowFrom = new float[8], healGrowUntil = new float[8];   // each client, from HealRpc
        private Transform[] healSprouts;
        private Vector3[] healSpots;
        private Transform[] healPacks;
        private byte healSeen;
        private static FieldInfo heartsField;
        private static bool heartsWarned;
        private static AudioClip healChime;

        // ---------------- placement ----------------
        // Evenly around the arena (between the boss's home and the walls), skipping spots near a winch or inside a prop.
        // Only static scene geometry decides, so every client finds the same spots.
        private void BuildHealSpots()
        {
            var list = new List<Vector3>();
            if (healPackSpots != null && healPackSpots.Length > 0)
                foreach (var s in healPackSpots) list.Add(FloorUnder(s));
            else
            {
                var winchAngles = new List<float>();
                foreach (var w in winches)
                    if (w != null && w.anchor) { Vector3 d = w.anchor.position - fightCenter; winchAngles.Add(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg); }
                int n = Mathf.Clamp(healPackCount, 0, 8);
                float[] offsets = { 0f, 14f, -14f, 28f, -28f };
                float[] radii = { .6f, .5f, .7f, .42f };
                for (int k = 0; k < n; k++)
                {
                    float baseAngle = 45f + k * 360f / n;
                    bool placed = false;
                    foreach (float r in radii)
                    {
                        foreach (float o in offsets)
                        {
                            float a = baseAngle + o;
                            bool nearWinch = false;
                            foreach (float wa in winchAngles) if (Mathf.Abs(Mathf.DeltaAngle(a, wa)) < 24f) nearWinch = true;
                            if (nearWinch) continue;
                            Vector3 p = fightCenter + Quaternion.Euler(0f, a, 0f) * Vector3.forward * (fightRadius * r);
                            p = FloorUnder(p);
                            if (Mathf.Abs(p.y - fightCenter.y) > 1.5f || Blocked(p)) continue;
                            list.Add(p); placed = true; break;
                        }
                        if (placed) break;
                    }
                }
            }
            if (list.Count > 8) list.RemoveRange(8, list.Count - 8);
            healSpots = list.ToArray();
            healPacks = new Transform[healSpots.Length];
            healSprouts = new Transform[healSpots.Length];
            for (int i = 0; i < healSpots.Length; i++) healPacks[i] = BuildCheese(i, healSpots[i]);
            for (int i = 0; i < healSpots.Length; i++) healSprouts[i] = BuildSprout(i, healSpots[i]);
            healSeen = healTaken.Value;
        }

        private readonly Collider[] blockHits = new Collider[16];
        private bool Blocked(Vector3 floor)
        {
            int n = Physics.OverlapCapsuleNonAlloc(floor + Vector3.up * .95f, floor + Vector3.up * 1.7f, .65f, blockHits, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = blockHits[i];
                if (!c || c.GetComponentInParent<NetworkMousePlayer>()) continue;
                if (boss && c.transform.IsChildOf(boss.transform)) continue;
                if (c.attachedRigidbody && !c.attachedRigidbody.isKinematic) continue;
                return true;
            }
            return false;
        }

        // ---------------- looks (each client) ----------------
        private Transform BuildCheese(int index, Vector3 at)
        {
            var root = new GameObject("Healing cheese " + index).transform;
            root.SetParent(transform, true);
            root.position = at;
            var spin = new GameObject("Spin").transform;
            spin.SetParent(root, false);
            spin.localPosition = Vector3.up * .7f;
            var mesh = new GameObject("Cheese", typeof(MeshFilter), typeof(MeshRenderer));
            mesh.transform.SetParent(spin, false);
            mesh.transform.localScale = Vector3.one * 1.15f;
            mesh.GetComponent<MeshFilter>().sharedMesh = CheeseMesh();
            var mr = mesh.GetComponent<MeshRenderer>();
            mr.sharedMaterial = CheeseMaterial();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var lightGo = new GameObject("Glow");
            lightGo.transform.SetParent(root, false);
            lightGo.transform.localPosition = Vector3.up * 1f;
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Point; l.color = new Color(1f, .82f, .3f); l.range = 3.5f; l.intensity = 2.2f; l.shadows = LightShadows.None;
            Motes(root);
            return root;
        }

        // The cheese growing back: same wedge, paler and not glowing, sitting on the floor and swelling until it is ready.
        private Transform BuildSprout(int index, Vector3 at)
        {
            var go = new GameObject("Healing cheese " + index + " (growing)", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, true);
            go.transform.position = at + Vector3.up * .02f;
            go.GetComponent<MeshFilter>().sharedMesh = CheeseMesh();
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = SproutMaterial();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.SetActive(false);
            return go.transform;
        }

        private static Material sproutMat;
        private static Material SproutMaterial()
        {
            if (sproutMat) return sproutMat;
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            sproutMat = new Material(shader) { name = "Healing cheese (growing)" };
            var pale = new Color(.95f, .8f, .42f);
            sproutMat.SetColor("_BaseColor", pale); sproutMat.SetColor("_Color", pale);
            sproutMat.SetFloat("_Smoothness", .2f);
            sproutMat.EnableKeyword("_EMISSION");
            sproutMat.SetColor("_EmissionColor", new Color(.16f, .11f, .02f));
            return sproutMat;
        }

        // A wedge of cheese, flat shaded (one face = its own vertices), with the rind side darker by normal only.
        private static Mesh cheeseMesh;
        private static Mesh CheeseMesh()
        {
            if (cheeseMesh) return cheeseMesh;
            const float h = .32f;
            Vector3 tip = new Vector3(0f, 0f, -.34f), bl = new Vector3(-.3f, 0f, .24f), br = new Vector3(.3f, 0f, .24f);
            Vector3 up = Vector3.up * h;
            var v = new List<Vector3>(); var t = new List<int>();
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { int s = v.Count; v.Add(a); v.Add(b); v.Add(c); v.Add(d); t.AddRange(new[] { s, s + 1, s + 2, s, s + 2, s + 3 }); }
            void Tri(Vector3 a, Vector3 b, Vector3 c) { int s = v.Count; v.Add(a); v.Add(b); v.Add(c); t.AddRange(new[] { s, s + 1, s + 2 }); }
            Vector3 center = new Vector3(0f, h * .5f, 0f);
            Tri(tip + up, bl + up, br + up);          // top
            Tri(tip, br, bl);                         // bottom
            Quad(bl, bl + up, tip + up, tip);         // left cut face
            Quad(tip, tip + up, br + up, br);         // right cut face
            Quad(br, br + up, bl + up, bl);           // rind (back)
            // make every face point outwards whatever the winding above
            for (int i = 0; i < t.Count; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(n, (a + b + c) / 3f - center) < 0f) { int tmp = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = tmp; }
            }
            cheeseMesh = new Mesh { name = "Healing cheese" };
            cheeseMesh.SetVertices(v); cheeseMesh.SetTriangles(t, 0);
            cheeseMesh.RecalculateNormals(); cheeseMesh.RecalculateBounds();
            return cheeseMesh;
        }

        private static Material cheeseMat;
        private static Material CheeseMaterial()
        {
            if (cheeseMat) return cheeseMat;
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            cheeseMat = new Material(shader) { name = "Healing cheese" };
            var yellow = new Color(1f, .78f, .22f);
            cheeseMat.SetColor("_BaseColor", yellow); cheeseMat.SetColor("_Color", yellow);
            cheeseMat.SetFloat("_Smoothness", .45f);
            cheeseMat.EnableKeyword("_EMISSION");
            cheeseMat.SetColor("_EmissionColor", new Color(.55f, .38f, .05f));   // glows a little in the dark arena
            cheeseMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            return cheeseMat;
        }

        // Slow golden motes rising around the cheese so it can be spotted from across the arena.
        private void Motes(Transform parent)
        {
            var go = new GameObject("Motes");
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.playOnAwake = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(.3f, .7f);
            main.startSize = new ParticleSystem.MinMaxCurve(.08f, .18f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, .9f, .45f), new Color(.75f, 1f, .45f));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 7f;
            var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Circle; shape.radius = .55f; shape.rotation = new Vector3(-90f, 0f, 0f);
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .25f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var mat = fireRing ? fireRing.FireMaterial : null;
            if (mat) go.GetComponent<ParticleSystemRenderer>().sharedMaterial = mat;
            ps.Play();
        }

        private void UpdateHealPacks(CerberusPhase p)
        {
            if (healSpots == null) BuildHealSpots();
            if (IsServer) ServerHealPacks(p);
            byte mask = healTaken.Value;
            bool hideAll = p == CerberusPhase.Defeated;   // the rescue scene keeps the arena clean
            for (int i = 0; i < healPacks.Length; i++)
            {
                var pack = healPacks[i]; if (!pack) continue;
                bool taken = (mask & (1 << i)) != 0, on = !taken && !hideAll;
                bool wasTaken = (healSeen & (1 << i)) != 0;
                if (wasTaken && !taken && !hideAll)   // grew back
                {
                    CerberusFeedback.Sparks(healSpots[i] + Vector3.up * .6f, new Color(1f, .85f, .35f), 14, 2.5f);
                    if (HealChime()) CerberusFeedback.Sound(HealChime(), healSpots[i] + Vector3.up, .35f, .8f, .02f, 30f);
                }
                if (pack.gameObject.activeSelf != on) pack.gameObject.SetActive(on);
                var sprout = healSprouts != null && i < healSprouts.Length ? healSprouts[i] : null;
                if (sprout)
                {
                    float grow = healGrowUntil[i] > healGrowFrom[i] ? Mathf.InverseLerp(healGrowFrom[i], healGrowUntil[i], Time.time) : -1f;
                    bool growing = taken && !hideAll && grow >= 0f && Time.time < healGrowUntil[i] + 1f;
                    if (sprout.gameObject.activeSelf != growing) sprout.gameObject.SetActive(growing);
                    if (growing)
                    {
                        float k = Mathf.Lerp(.25f, .9f, grow);
                        // the last seconds it starts to wobble: about to come back
                        float wob = grow > .8f ? Mathf.Sin(Time.time * 18f) * 6f * (grow - .8f) * 5f : 0f;
                        sprout.localScale = Vector3.one * k;
                        sprout.rotation = Quaternion.Euler(0f, i * 90f + 20f, wob);
                    }
                }
                if (!on) continue;
                var spin = pack.GetChild(0);
                spin.localPosition = Vector3.up * (.7f + Mathf.Sin(Time.time * 2.2f + i) * .12f);
                spin.localRotation = Quaternion.Euler(0f, Time.time * 70f + i * 90f, 0f);
            }
            healSeen = mask;
        }

        // ---------------- server ----------------
        private void ServerHealPacks(CerberusPhase p)
        {
            byte mask = healTaken.Value;
            for (int i = 0; i < healSpots.Length; i++)
            {
                byte bit = (byte)(1 << i);
                if ((mask & bit) != 0)
                {
                    if (Time.time >= healBackAt[i]) mask = (byte)(mask & ~bit);
                    continue;
                }
                if (!Active(p)) continue;   // eaten only while the fight is on
                foreach (var c in NetworkManager.ConnectedClientsList)
                {
                    if (!c.PlayerObject || !c.PlayerObject.TryGetComponent(out MouseHealth hp)) continue;
                    if (hp.IsDead || hp.CurrentHearts >= hp.MaximumHearts) continue;
                    Vector3 pos = c.PlayerObject.transform.position;
                    if (CerberusPuzzleUtil.FlatDistance(pos, healSpots[i]) > healPickupRadius || Mathf.Abs(pos.y - healSpots[i].y) > 2.5f) continue;
                    int before = hp.CurrentHearts;
                    if (!Heal(hp, healAmount)) continue;
                    float wait = Mathf.Min(healRespawnMax, healRespawnSeconds + healRespawnStep * healEaten[i]);
                    healEaten[i]++;
                    mask |= bit; healBackAt[i] = Time.time + wait;
                    HealRpc((byte)i, c.ClientId, (byte)(hp.CurrentHearts - before), wait);
                    break;
                }
            }
            if (mask != healTaken.Value) healTaken.Value = mask;
        }

        private void ResetHealPacks()
        {
            if (!IsServer) return;
            healTaken.Value = 0;
            System.Array.Clear(healBackAt, 0, healBackAt.Length);
            System.Array.Clear(healEaten, 0, healEaten.Length);
        }

        // MouseHealth (team script) has no heal call: its synced heart count is set directly, the same way
        // its own respawn does it (the HUD and hit flash follow the change by themselves).
        private static bool Heal(MouseHealth hp, int amount)
        {
            if (heartsField == null) heartsField = typeof(MouseHealth).GetField("current", BindingFlags.Instance | BindingFlags.NonPublic);
            var hearts = heartsField != null ? heartsField.GetValue(hp) as NetworkVariable<int> : null;
            if (hearts == null)
            {
                if (!heartsWarned) { heartsWarned = true; Debug.LogWarning("[Cerberus] MouseHealth.current not found: healing cheese cannot heal."); }
                return false;
            }
            int now = hearts.Value, to = Mathf.Min(hp.MaximumHearts, now + amount);
            if (to <= now) return false;
            hearts.Value = to;
            return true;
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void HealRpc(byte index, ulong who, byte hearts, float growSeconds)
        {
            if (healSpots == null || index >= healSpots.Length) return;
            healGrowFrom[index] = Time.time; healGrowUntil[index] = Time.time + growSeconds;
            Vector3 at = healSpots[index] + Vector3.up * .7f;
            CerberusFeedback.Sparks(at, new Color(1f, .85f, .35f), 30, 4f);
            CerberusFeedback.Sparks(at, new Color(.6f, 1f, .45f), 18, 2.5f);
            if (HealChime()) CerberusFeedback.Sound(HealChime(), at, .7f, 1f, .03f, 40f);
            Vector3 head = at + Vector3.up * 1.2f;
            if (NetworkManager && NetworkManager.SpawnManager != null)
            {
                var po = NetworkManager.SpawnManager.GetPlayerNetworkObject(who);
                if (po) head = po.transform.position + Vector3.up * 2.1f;
            }
            popups.Add((head, "체력 +" + hearts, false, Time.time));
        }

        // A short rising chime (made in code: no sound file to set up).
        private static AudioClip HealChime()
        {
            if (healChime) return healChime;
            const int rate = 44100; const float len = .75f;
            var data = new float[(int)(rate * len)];
            float[] notes = { 784f, 988f, 1175f, 1568f };
            for (int n = 0; n < notes.Length; n++)
            {
                int start = (int)(n * .085f * rate);
                for (int i = start; i < data.Length; i++)
                {
                    float t = (i - start) / (float)rate;
                    float env = Mathf.Min(1f, t * 200f) * Mathf.Exp(-t * 6f);
                    data[i] += (Mathf.Sin(2f * Mathf.PI * notes[n] * t) + .3f * Mathf.Sin(4f * Mathf.PI * notes[n] * t)) * env * .22f;
                }
            }
            healChime = AudioClip.Create("Cerberus heal chime", data.Length, 1, rate, false);
            healChime.SetData(data, 0);
            return healChime;
        }
    }
}
