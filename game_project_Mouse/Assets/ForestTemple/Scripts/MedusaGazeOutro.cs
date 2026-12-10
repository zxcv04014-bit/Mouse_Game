using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

namespace ForestTemple
{
    /// <summary>
    /// Medusa's defeat, played as a cutscene instead of a death fall: she reels (close-up on her face), slithers onto
    /// her dais, rears up and smashes it to rubble, and dives down the burrow she tore open underneath. The hole stays:
    /// the exit to Cerberus (MedusaSecretExit_ToCerberus) moves onto it, so the party follows her down. Every client
    /// plays it from one synced start time and start position, so no transforms are streamed while it runs.
    ///
    /// Also here: the follow camera passes through her (CameraPassThrough), mice walk through her body instead of
    /// being shoved, she fades while the camera is inside her or she hides the local mouse, and her tail sways in an
    /// S while she moves.
    /// </summary>
    public sealed partial class MedusaGazeEncounter
    {
        public static MedusaGazeEncounter Instance { get; private set; }

        private readonly NetworkVariable<double> defeatedAt = new NetworkVariable<double>(-1);
        private readonly NetworkVariable<Vector3> outroStart = new NetworkVariable<Vector3>();

        // Timeline (seconds after the killing blow): a short coil, a leap onto the dais, a head-first plunge straight
        // into it, the dais bursting into a dust cloud, and the burrow showing once the dust clears.
        private const float CoilSeconds = .55f, DiveSeconds = .5f, SmashLag = .18f, RevealAfterSmash = 1.15f,
            HoldAfterSmash = 3.9f, BodyCenterHeight = 1.9f, HoleRadius = 1.75f;

        private Transform dais, outroHead;
        private Vector3 daisCenter, backDirection = Vector3.back;
        private float daisTop, floorY;
        private Renderer[] daisRenderers;
        private Collider[] daisColliders;
        private GameObject burrow;
        private Transform[] rubble;
        private Vector3[] rubbleVelocity, rubbleSpin;
        private bool smashed, jumpPlayed, revealed, vanished, exitMoved;
        private Vector3 facingOffset;
        private ParticleSystem smashDust;
        private Renderer[] bodyRenderers;
        private static readonly System.Reflection.FieldInfo RespawnAtField = typeof(MouseHealth).GetField("respawnAt",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        private bool OutroStarted => IsSpawned && defeatedAt.Value >= 0;
        private float OutroTime => OutroStarted ? (float)(NetworkManager.ServerTime.Time - defeatedAt.Value) : -1f;
        private float JumpSeconds
        {
            get
            {
                float distance = Vector3.ProjectOnPlane(daisCenter - outroStart.Value, Vector3.up).magnitude;
                return Mathf.Clamp(distance / 8f, .65f, 1.25f);
            }
        }
        private float JumpAt => CoilSeconds;
        private float DiveAt => JumpAt + JumpSeconds;
        private float SmashAt => DiveAt + SmashLag;
        private float RevealAt => SmashAt + RevealAfterSmash;
        private float OutroLength => SmashAt + HoldAfterSmash;
        public bool IsOutroPlaying => OutroStarted && OutroTime < OutroLength;
        /// <summary>Her entrance or escape cutscene is on screen (HUDs hide).</summary>
        public static bool CutsceneActive => Instance && Instance.IsSpawned
            && (Instance.IsOutroPlaying || (Instance.approach && Instance.approach.IsIntroPlaying));

        // ---------------- setup (every peer) ----------------
        private void SetupOutro()
        {
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == "Medusa Dais") { dais = t; break; }
                if (dais) break;
            }
            if (animator) foreach (var bone in animator.GetComponentsInChildren<Transform>(true)) if (bone.name == "Head") { outroHead = bone; break; }
            daisCenter = dais ? dais.position : homePosition;
            floorY = daisCenter.y;
            daisTop = homePosition.y;
            if (dais)
            {
                daisRenderers = dais.GetComponentsInChildren<Renderer>(true);
                daisColliders = dais.GetComponentsInChildren<Collider>(true);
                float top = float.NegativeInfinity, bottom = float.PositiveInfinity;
                foreach (var r in daisRenderers) { top = Mathf.Max(top, r.bounds.max.y); bottom = Mathf.Min(bottom, r.bounds.min.y); }
                if (!float.IsInfinity(top)) { daisTop = top; floorY = bottom; }
            }
            daisCenter.y = floorY;
            if (approach)
            {
                approach.GetArenaRespawn(0, out var entrance, out _);
                Vector3 back = Vector3.ProjectOnPlane(entrance - daisCenter, Vector3.up);
                if (back.sqrMagnitude > 1f) backDirection = back.normalized;
            }
            if (facing) facingOffset = facing.position - transform.position;
            if (IsClient) BuildBurrow();
            InitTailWave();
        }

        // The hole she tears open where the dais stood: a black pit with a broken rim of packed earth and stones.
        // Hidden until the smash. No colliders: mice can walk to its edge, where the exit volume waits.
        private void BuildBurrow()
        {
            burrow = new GameObject("Medusa Burrow (runtime)");
            burrow.transform.position = daisCenter + Vector3.up * .015f;
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            var dark = new Material(unlit ? unlit : lit) { name = "Burrow Dark" };
            dark.SetColor("_BaseColor", new Color(.01f, .008f, .006f));
            var earth = new Material(lit) { name = "Burrow Earth" };
            earth.SetColor("_BaseColor", new Color(.21f, .15f, .1f));
            earth.SetFloat("_Smoothness", .05f);
            AddDisc("Burrow Earth Ring", HoleRadius + .55f, .0f, earth);
            AddDisc("Burrow Hole", HoleRadius, .01f, dark);
            AddDisc("Burrow Throat", HoleRadius * .7f, .015f, dark);
            var random = new System.Random(11);
            for (int i = 0; i < 16; i++)
            {
                // Heaped earth and broken floor stones around the edge.
                float a = i / 16f * Mathf.PI * 2f + (float)random.NextDouble() * .3f;
                var lump = GameObject.CreatePrimitive(i % 4 == 0 ? PrimitiveType.Cube : PrimitiveType.Sphere);
                Destroy(lump.GetComponent<Collider>());
                lump.name = "Burrow Rim";
                lump.transform.SetParent(burrow.transform, false);
                float r = HoleRadius + .15f + .25f * (float)random.NextDouble();
                lump.transform.localPosition = new Vector3(Mathf.Cos(a) * r, .05f, Mathf.Sin(a) * r);
                lump.transform.localRotation = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, (float)random.NextDouble() * 25f);
                float size = .45f + .35f * (float)random.NextDouble();
                lump.transform.localScale = new Vector3(size * 1.4f, size * .45f, size);
                lump.GetComponent<Renderer>().sharedMaterial = earth;
            }
            smashDust = MakeDust(burrow.transform);
            burrow.SetActive(false);
        }

        private void AddDisc(string name, float radius, float y, Material material)
        {
            const int segments = 28;
            var vertices = new Vector3[segments + 1];
            var triangles = new int[segments * 3];
            for (int i = 0; i < segments; i++)
            {
                // A ragged edge reads as dug, not drawn.
                float a = i / (float)segments * Mathf.PI * 2f;
                float r = radius * (1f + .07f * Mathf.Sin(i * 2.7f) + .04f * Mathf.Sin(i * 5.3f));
                vertices[i + 1] = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                triangles[i * 3] = 0; triangles[i * 3 + 1] = i + 2 > segments ? 1 : i + 2; triangles[i * 3 + 2] = i + 1;
            }
            var mesh = new Mesh { name = name, vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(burrow.transform, false);
            go.transform.localPosition = new Vector3(0f, y, 0f);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        private static ParticleSystem MakeDust(Transform parent)
        {
            var go = new GameObject("Burrow Dust");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, .3f, 0f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false; main.loop = false; main.duration = 1.5f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 4f);
            main.startSize = new ParticleSystem.MinMaxCurve(1.4f, 3.2f);
            main.startColor = new Color(.5f, .44f, .36f, .85f);
            main.gravityModifier = -.06f;   // the cloud billows up, not just out
            main.maxParticles = 260;
            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 130), new ParticleSystem.Burst(.25f, 60), new ParticleSystem.Burst(.7f, 40) });
            var limit = ps.limitVelocityOverLifetime;
            limit.enabled = true; limit.limit = .9f; limit.dampen = .07f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Hemisphere;
            shape.radius = HoleRadius * .8f;
            shape.rotation = new Vector3(-90f, 0f, 0f);
            var color = ps.colorOverLifetime;
            color.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .12f), new GradientAlphaKey(0f, 1f) });
            color.color = gradient;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, .5f, 1f, 2f));
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader)
            {
                var material = new Material(shader);
                material.SetFloat("_Surface", 1f);
                material.SetColor("_BaseColor", Color.white);
                material.SetOverrideTag("RenderType", "Transparent");
                material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                material.SetInt("_ZWrite", 0);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)RenderQueue.Transparent;
                var soft = new Texture2D(64, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < 64; y++)
                    for (int x = 0; x < 64; x++)
                    {
                        float d = Vector2.Distance(new Vector2(x, y), new Vector2(31.5f, 31.5f)) / 31.5f;
                        soft.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(1f - d) * Mathf.Clamp01(1f - d)));
                    }
                soft.Apply();
                material.SetTexture("_BaseMap", soft);
                renderer.sharedMaterial = material;
            }
            return ps;
        }

        // ---------------- server ----------------
        private void ServerBeginOutro(double now)
        {
            if (defeatedAt.Value >= 0) return;
            if (pulledClaw.Value) CancelPulledClaw();
            secondBind.Value = false;
            attackKind.Value = (byte)Phase.Defeated;
            health.Invulnerable = true;
            outroStart.Value = transform.position;
            defeatedAt.Value = now;
            ServerKeepDefeated();
        }

        // MouseHealth stands every downed thing back up after respawnSeconds; the escaped boss stays down, so the
        // exit (which waits for a dead guardian) stays open.
        private void ServerKeepDefeated()
        {
            if (RespawnAtField != null && health && health.IsDead) RespawnAtField.SetValue(health, double.MaxValue);
        }

        // ---------------- every peer ----------------
        private void UpdateOutro()
        {
            float t = OutroTime;
            Vector3 start = outroStart.Value;
            Vector3 flat = Vector3.ProjectOnPlane(daisCenter - start, Vector3.up);
            Vector3 dir = flat.sqrMagnitude > .01f ? flat.normalized : -backDirection;
            Vector3 topCenter = new Vector3(daisCenter.x, daisTop, daisCenter.z);
            // Her body's middle follows the path; she pitches over it (0 = upright, 180 = head straight down).
            Vector3 center;
            float pitch;
            if (t < JumpAt)
            {
                // Coils: sinks a little and leans back, turning toward the dais.
                float k = Mathf.SmoothStep(0f, 1f, t / CoilSeconds);
                center = start + Vector3.up * (BodyCenterHeight - .35f * k);
                pitch = -14f * k;
            }
            else if (t < DiveAt)
            {
                // Leap: an arc up and over, flipping forward until she points head-down above the dais.
                float k = (t - JumpAt) / JumpSeconds;
                Vector3 from = start + Vector3.up * (BodyCenterHeight - .35f);
                Vector3 to = topCenter + Vector3.up * (BodyCenterHeight + .4f);
                float apex = 2.4f + flat.magnitude * .12f;
                center = Vector3.Lerp(from, to, k) + Vector3.up * (4f * apex * k * (1f - k));
                pitch = Mathf.Lerp(-14f, 180f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((k - .1f) / .9f)));
            }
            else
            {
                // Plunge: straight down into the dais, head first, fast; the tail follows her in.
                float k = Mathf.Clamp01((t - DiveAt) / DiveSeconds);
                center = topCenter + Vector3.up * Mathf.Lerp(BodyCenterHeight + .4f, -BodyCenterHeight - 2.6f, k * k * (1.6f - .6f * k));
                pitch = 180f;
            }
            Quaternion yaw = Quaternion.LookRotation(t < JumpAt * .5f && facing
                ? Vector3.Slerp(Vector3.ProjectOnPlane(facing.forward, Vector3.up).normalized, dir, t / (JumpAt * .5f))
                : dir, Vector3.up);
            Quaternion q = yaw * Quaternion.Euler(pitch, 0f, 0f);
            if (facing) facing.rotation = q;
            transform.position = center - q * (Vector3.up * BodyCenterHeight) - facingOffset;

            if (IsClient && animator && !jumpPlayed && t >= JumpAt)
            {
                jumpPlayed = true;
                hitClipUntil = -1f;
                if (animator.HasState(0, Animator.StringToHash("Base Layer.Move")))
                    animator.CrossFadeInFixedTime("Base Layer.Move", .1f);
                GameSfx.PlayAt(clawSwipeSound, transform.position + Vector3.up * 2f, 1f, .8f, 5f, 45f);
            }
            if (!smashed && t >= SmashAt) Smash(t - SmashAt);
            if (!revealed && t >= RevealAt)
            {
                // The dust is at its thickest now: the burrow is simply there when it clears.
                revealed = true;
                if (burrow) burrow.SetActive(true);
            }
            UpdateRubble();

            bool gone = t >= DiveAt + DiveSeconds;
            if (gone != vanished)
            {
                vanished = gone;
                foreach (var r in BodyRenderers()) if (r) r.enabled = !gone;
                foreach (var c in GetComponentsInChildren<Collider>(true)) if (c) c.enabled = !gone;
            }
        }

        // The dais bursts: it disappears into flying chunks and dust, the burrow shows, and the exit moves onto it.
        private void Smash(float late)
        {
            smashed = true;
            if (daisRenderers != null) foreach (var r in daisRenderers) if (r && !(r is ParticleSystemRenderer)) r.enabled = false;
            if (daisColliders != null) foreach (var c in daisColliders) if (c) c.enabled = false;
            if (escapeExit && !exitMoved)
            {
                exitMoved = true;
                escapeExit.transform.position = daisCenter;
                escapeExit.transform.rotation = Quaternion.LookRotation(-backDirection, Vector3.up);
                Physics.SyncTransforms();
            }
            if (!IsClient) return;
            if (late > 1.5f) return; // joined after the smash: no fresh debris or sound
            if (smashDust) { smashDust.transform.SetParent(null, true); smashDust.Play(); }
            if (approach) approach.PlayStoneDoorSound(daisCenter + Vector3.up);
            GameSfx.PlayAt(petrifyBlastSound, daisCenter + Vector3.up, petrifyBlastVolume * .8f, .7f, 6f, 50f);
            smashShakeUntil = Time.time + .75f;
            // Weathered grey stone with a mossy tint, like the dais' broken edge (its own top is a bright cap colour).
            var stone = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Dais Rubble" };
            stone.SetColor("_BaseColor", new Color(.42f, .4f, .35f));
            stone.SetFloat("_Smoothness", .08f);
            var random = new System.Random(5);
            rubble = new Transform[18];
            rubbleVelocity = new Vector3[rubble.Length];
            rubbleSpin = new Vector3[rubble.Length];
            for (int i = 0; i < rubble.Length; i++)
            {
                float a = i / (float)rubble.Length * Mathf.PI * 2f + (float)random.NextDouble() * .4f;
                Vector3 outward = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                var chunk = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(chunk.GetComponent<Collider>());
                chunk.name = "Dais Rubble";
                float size = .3f + .45f * (float)random.NextDouble();
                chunk.transform.localScale = new Vector3(size * 1.3f, size * .6f, size);
                chunk.transform.position = daisCenter + outward * (1.2f + .9f * (float)random.NextDouble()) + Vector3.up * (daisTop - floorY) * .6f;
                chunk.transform.rotation = Random.rotation;
                if (stone) chunk.GetComponent<Renderer>().sharedMaterial = stone;
                rubble[i] = chunk.transform;
                rubbleVelocity[i] = outward * (2.5f + 3f * (float)random.NextDouble()) + Vector3.up * (3f + 3.5f * (float)random.NextDouble());
                rubbleSpin[i] = new Vector3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble()) * 540f;
            }
        }

        private float smashShakeUntil = -1f;

        private void UpdateRubble()
        {
            if (rubble == null) return;
            float dt = Time.deltaTime;
            for (int i = 0; i < rubble.Length; i++)
            {
                var chunk = rubble[i];
                if (!chunk) continue;
                Vector3 v = rubbleVelocity[i];
                if (v.sqrMagnitude < .0004f) continue;
                v.y -= 14f * dt;
                Vector3 p = chunk.position + v * dt;
                float rest = floorY + chunk.localScale.y * .35f;
                if (p.y < rest)
                {
                    p.y = rest;
                    v = new Vector3(v.x * .45f, Mathf.Abs(v.y) * .28f, v.z * .45f);
                    if (v.y < .6f) v.y = 0f;
                    rubbleSpin[i] *= .4f;
                    if (new Vector2(v.x, v.z).sqrMagnitude < .05f && v.y <= 0f) v = Vector3.zero;
                }
                chunk.position = p;
                chunk.Rotate(rubbleSpin[i] * dt, Space.World);
                rubbleVelocity[i] = v;
            }
        }

        private Renderer[] BodyRenderers()
        {
            if (bodyRenderers == null)
                bodyRenderers = animator ? animator.GetComponentsInChildren<Renderer>(true) : GetComponentsInChildren<Renderer>(true);
            return bodyRenderers;
        }

        /// <summary>Camera for the escape cutscene: her face as the blow lands, then a wide shot of the dais from the
        /// arena that pushes in as she smashes it and dives down the hole.</summary>
        public bool TryGetOutroCamera(out Vector3 position, out Quaternion rotation, out float fieldOfView)
        {
            position = default; rotation = Quaternion.identity; fieldOfView = 50f;
            if (!IsOutroPlaying) return false;
            float t = OutroTime;
            Vector3 across = Vector3.Cross(Vector3.up, backDirection);
            float sideSign = Vector3.Dot(outroStart.Value - daisCenter, across) > 0f ? 1f : -1f;
            Vector3 far = daisCenter + backDirection * 10.5f + across * (3.2f * sideSign) + Vector3.up * 4.6f;
            Vector3 near = daisCenter + backDirection * 7.4f + across * (2.2f * sideSign) + Vector3.up * 3.6f;
            float push = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / OutroLength));
            position = Vector3.Lerp(far, near, push);
            Vector3 medusa = vanished ? daisCenter : transform.position + facingOffset + (facing ? facing.rotation : Quaternion.identity) * (Vector3.up * BodyCenterHeight);
            float onHole = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - DiveAt) / 1.2f));
            Vector3 focus = Vector3.Lerp(Vector3.Lerp(medusa, daisCenter + Vector3.up * 1.2f, .3f), daisCenter + Vector3.up * .4f, onHole);
            if (Time.time < smashShakeUntil)
            {
                float k = (smashShakeUntil - Time.time) / .75f;
                position += new Vector3(Mathf.Sin(Time.time * 61f), Mathf.Sin(Time.time * 47f + 1f), Mathf.Sin(Time.time * 53f + 2f)) * (.22f * k);
            }
            rotation = Quaternion.LookRotation(focus - position);
            fieldOfView = Mathf.Lerp(50f, 43f, push);
            return true;
        }

        private static Vector3 ClearShot(Vector3 from, Vector3 direction, float distance)
        {
            if (Physics.SphereCast(from, .4f, direction, out var hit, distance, ~0, QueryTriggerInteraction.Ignore)
                && !hit.collider.GetComponentInParent<NetworkMousePlayer>() && !hit.collider.GetComponentInParent<CameraPassThrough>())
                distance = Mathf.Max(1.5f, hit.distance - .6f);
            return from + direction * distance;
        }

        // ---------------- tail: S-shaped sway while she moves ----------------
        private Transform[] tailBones;
        private Vector3 lastTailPosition;
        private float tailWeight, tailPhase;

        private void InitTailWave()
        {
            if (!animator) return;
            var list = new System.Collections.Generic.List<Transform>();
            for (int i = 1; i <= 7; i++)
            {
                Transform found = null;
                foreach (var t in animator.GetComponentsInChildren<Transform>(true)) if (t.name == "Tail0" + i) { found = t; break; }
                if (found) list.Add(found);
            }
            tailBones = list.ToArray();
            lastTailPosition = transform.position;
        }

        // Runs after the animator: a travelling wave bends each tail joint sideways, stronger toward the tip, so the
        // tail draws an S behind her. Scales with how fast she is moving; still when she stands.
        private void UpdateTailWave()
        {
            if (tailBones == null || tailBones.Length == 0 || vanished) return;
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            float speed = Vector3.ProjectOnPlane(transform.position - lastTailPosition, Vector3.up).magnitude / dt;
            lastTailPosition = transform.position;
            float target = Mathf.Clamp01(speed / 2.2f);
            tailWeight = Mathf.MoveTowards(tailWeight, target, dt * (target > tailWeight ? 3f : 1.5f));
            tailPhase += dt * Mathf.Lerp(3.2f, 7.5f, tailWeight);
            if (tailWeight < .01f) return;
            for (int i = 0; i < tailBones.Length; i++)
            {
                if (!tailBones[i]) continue;
                float along = (i + 1f) / tailBones.Length;
                float angle = Mathf.Sin(tailPhase - i * .95f) * Mathf.Lerp(9f, 20f, along) * tailWeight;
                tailBones[i].rotation = Quaternion.AngleAxis(angle, Vector3.up) * tailBones[i].rotation;
            }
        }

        // ---------------- fade when the camera is inside her or she blocks the view ----------------
        private Material[][] fadeOriginal, fadeClone;
        private float fadeAlpha = 1f;
        private readonly Collider[] fadeHits = new Collider[16];
        private readonly RaycastHit[] fadeCasts = new RaycastHit[16];
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private void UpdateCameraFade()
        {
            if (!IsClient || vanished) return;
            var cam = Camera.main;
            if (!cam) return;
            bool cutscene = (approach && approach.IsIntroPlaying) || IsOutroPlaying;
            float target = 1f;
            if (!cutscene)
            {
                Vector3 eye = cam.transform.position;
                int n = Physics.OverlapSphereNonAlloc(eye, .5f, fadeHits, ~0, QueryTriggerInteraction.Collide);
                for (int i = 0; i < n; i++)
                    if (fadeHits[i] && fadeHits[i].transform.IsChildOf(transform)) { target = .16f; break; }
                var local = MouseNetworkSession.LocalPlayer;
                if (target > .5f && local)
                {
                    Vector3 from = local.transform.position + Vector3.up * 1.1f;
                    Vector3 ray = eye - from;
                    float length = ray.magnitude;
                    if (length > .3f)
                    {
                        int m = Physics.SphereCastNonAlloc(from, .25f, ray / length, fadeCasts, length, ~0, QueryTriggerInteraction.Collide);
                        for (int i = 0; i < m; i++)
                            if (fadeCasts[i].collider && fadeCasts[i].collider.transform.IsChildOf(transform)) { target = .32f; break; }
                    }
                }
            }
            // Hold the faded look for a moment once it starts: grazing her outline must not make her blink.
            if (target < 1f) { fadeTarget = Mathf.Min(fadeTarget, target); fadeHoldUntil = Time.time + .6f; }
            else if (Time.time >= fadeHoldUntil) fadeTarget = 1f;
            fadeAlpha = Mathf.MoveTowards(fadeAlpha, fadeTarget, Time.deltaTime * (fadeTarget < fadeAlpha ? 3.5f : 1.6f));
            ApplyFade(fadeAlpha);
        }

        private float fadeTarget = 1f, fadeHoldUntil, nextPassThrough;
        private readonly System.Collections.Generic.HashSet<Collider> passThroughDone = new System.Collections.Generic.HashSet<Collider>();

        // Mice walk through her instead of being shoved by her solid body every frame while she slides into them
        // (that shove is what made the view, and her, shake). Her attacks never relied on touching.
        private void UpdatePlayerPassThrough()
        {
            if (Time.time < nextPassThrough) return;
            nextPassThrough = Time.time + .5f;
            var own = GetComponentsInChildren<Collider>(true);
            foreach (var mouse in FindObjectsByType<NetworkMousePlayer>(FindObjectsSortMode.None))
                foreach (var theirs in mouse.GetComponentsInChildren<Collider>(true))
                {
                    if (!theirs || theirs.isTrigger || !passThroughDone.Add(theirs)) continue;
                    foreach (var mine in own) if (mine && !mine.isTrigger) Physics.IgnoreCollision(mine, theirs, true);
                }
        }

        private void ApplyFade(float alpha)
        {
            var renderers = BodyRenderers();
            if (fadeOriginal == null)
            {
                if (alpha >= .999f) return;
                fadeOriginal = new Material[renderers.Length][];
                fadeClone = new Material[renderers.Length][];
                var template = Resources.Load<Material>("MedusaFx/MedusaFadeTemplate");
                for (int r = 0; r < renderers.Length; r++)
                {
                    if (!renderers[r] || renderers[r] is ParticleSystemRenderer || renderers[r] is LineRenderer) continue;
                    var shared = renderers[r].sharedMaterials;
                    fadeOriginal[r] = shared;
                    fadeClone[r] = new Material[shared.Length];
                    for (int i = 0; i < shared.Length; i++)
                        if (shared[i]) fadeClone[r][i] = MakeFadeMaterial(shared[i], template);
                }
            }
            bool faded = alpha < .999f;
            for (int r = 0; r < renderers.Length; r++)
            {
                if (!renderers[r] || fadeOriginal[r] == null) continue;
                renderers[r].sharedMaterials = faded ? fadeClone[r] : fadeOriginal[r];
                if (!faded) continue;
                for (int i = 0; i < fadeClone[r].Length; i++)
                {
                    var m = fadeClone[r][i];
                    if (!m || !m.HasProperty(BaseColorId)) continue;
                    Color c = fadeOriginal[r][i].HasProperty(BaseColorId) ? fadeOriginal[r][i].GetColor(BaseColorId) : Color.white;
                    c.a *= alpha;
                    m.SetColor(BaseColorId, c);
                }
            }
        }

        private static Material MakeFadeMaterial(Material source, Material template)
        {
            Material m;
            if (template && template.shader == source.shader)
            {
                m = new Material(template);
                m.CopyPropertiesFromMaterial(source);
            }
            else m = new Material(source);
            m.name = source.name + " (fade)";   // keeps the MedusaBoss_Body prefix the hit flash looks for
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            m.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
            m.SetInt("_DstBlendAlpha", (int)BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 1);   // keeps her own back parts hidden behind her front parts
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHATEST_ON");
            m.renderQueue = (int)RenderQueue.Transparent;
            return m;
        }
    }
}
