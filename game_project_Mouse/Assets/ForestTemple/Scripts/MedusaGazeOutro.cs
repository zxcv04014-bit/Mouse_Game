using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

namespace ForestTemple
{
    /// <summary>
    /// Medusa's defeat, played as a cutscene instead of a death fall: she slithers beside her dais, rears up and
    /// smashes it, and dives head first into the ground it broke open. The hole stays: the exit to Cerberus
    /// (MedusaSecretExit_ToCerberus) moves onto it, so the party follows her down. Every client plays it from one synced
    /// start time and start position, so no transforms are streamed while it runs.
    ///
    /// Also here: the follow camera passes through her (CameraPassThrough), mice cannot walk into her body, and her tail
    /// sways in an S while she moves.
    /// </summary>
    public sealed partial class MedusaGazeEncounter
    {
        public static MedusaGazeEncounter Instance { get; private set; }

        private readonly NetworkVariable<double> defeatedAt = new NetworkVariable<double>(-1);
        private readonly NetworkVariable<Vector3> outroStart = new NetworkVariable<Vector3>();

        // Timeline (seconds after the killing blow): she slithers to the side of her dais, rears up and smashes it,
        // then dives head first into the broken ground, her tail curving after her, while the dust hides the hole.
        private const float SlitherAt = .35f, SlitherSpeed = 3.4f, RearSeconds = .75f, DiveDelay = .4f, DiveSeconds = 1.7f,
            RevealAfterSmash = .3f, HoldAfterSmash = 3.9f, HipHeight = 1f, DiveDepth = 5.5f, HoleRadius = 1.75f;

        private Transform dais, outroHead;
        private Vector3 daisCenter, backDirection = Vector3.back;
        private float daisTop, floorY;
        private Renderer[] daisRenderers;
        private Collider[] daisColliders;
        private GameObject burrow;
        private Transform[] rubble;
        private Vector3[] rubbleVelocity, rubbleSpin;
        private bool smashed, rearPlayed, divePlayed, revealed, vanished, exitMoved;
        private float groundY, tailCurl;
        private Vector3 facingOffset;
        private ParticleSystem smashDust;
        private Renderer[] bodyRenderers;
        private static readonly System.Reflection.FieldInfo RespawnAtField = typeof(MouseHealth).GetField("respawnAt",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        private bool OutroStarted => IsSpawned && defeatedAt.Value >= 0;
        private float OutroTime => OutroStarted ? (float)(NetworkManager.ServerTime.Time - defeatedAt.Value) : -1f;
        private float SlitherSeconds => Mathf.Clamp(Vector3.ProjectOnPlane(ApproachPoint() - outroStart.Value, Vector3.up).magnitude / SlitherSpeed, .5f, 3f);
        private float ArriveAt => SlitherAt + SlitherSeconds;
        private float SmashAt => ArriveAt + RearSeconds;
        private float DiveAt => SmashAt + DiveDelay;
        private float RevealAt => SmashAt + RevealAfterSmash;
        private float OutroLength => SmashAt + HoldAfterSmash;
        // Across from the camera's side of the dais, so the dais stays in view in front of her.
        private float ShotSide => Vector3.Dot(outroStart.Value - daisCenter, Vector3.Cross(Vector3.up, backDirection)) > 0f ? 1f : -1f;
        private Vector3 ApproachPoint()
        {
            Vector3 across = Vector3.Cross(Vector3.up, backDirection);
            Vector3 p = daisCenter - across * (ShotSide * 3.3f) + backDirection * .6f;
            p.y = groundY;
            return p;
        }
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
            groundY = MeasureGround();
            if (IsClient) BuildBurrow();
            InitTailWave();
        }

        // The hole she tears open where the dais stood: a black pit with a broken rim of packed earth and stones.
        // Hidden until the smash. No colliders: mice can walk to its edge, where the exit volume waits.
        private void BuildBurrow()
        {
            burrow = new GameObject("Medusa Burrow (runtime)");
            burrow.transform.position = new Vector3(daisCenter.x, groundY, daisCenter.z);
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            var dark = new Material(unlit ? unlit : lit) { name = "Burrow Dark" };
            dark.SetColor("_BaseColor", new Color(.01f, .008f, .006f));
            var earth = new Material(lit) { name = "Burrow Earth" };
            earth.SetColor("_BaseColor", new Color(.21f, .15f, .1f));
            earth.SetFloat("_Smoothness", .05f);
            // Stacked a few centimetres apart so they never fight each other or the floor for the same pixels.
            AddDisc("Burrow Earth Ring", HoleRadius + .55f, .03f, earth);
            AddDisc("Burrow Hole", HoleRadius, .06f, dark);
            AddDisc("Burrow Throat", HoleRadius * .7f, .09f, dark);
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
            renderer.receiveShadows = false;
        }

        // The floor around the dais: the highest hit of a ring of rays just outside it (the dais' own bottom can sit
        // below the floor tiles, which hid half of the hole).
        private float MeasureGround()
        {
            float best = float.NegativeInfinity;
            for (int i = 0; i < 12; i++)
            {
                float a = i / 12f * Mathf.PI * 2f;
                Vector3 at = daisCenter + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 3f + Vector3.up * 2f;
                if (Physics.Raycast(at, Vector3.down, out var hit, 5f, ~0, QueryTriggerInteraction.Ignore)
                    && !hit.collider.transform.IsChildOf(transform) && !hit.collider.GetComponentInParent<NetworkMousePlayer>()
                    && (!dais || !hit.collider.transform.IsChildOf(dais)))
                    best = Mathf.Max(best, hit.point.y);
            }
            return float.IsInfinity(best) ? floorY : best;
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
            Vector3 approach = ApproachPoint();
            Vector3 toDais = Vector3.ProjectOnPlane(daisCenter - approach, Vector3.up).normalized;
            Vector3 hip;            // her hip (where the tail starts) follows the path
            Vector3 look;
            float pitch = 0f;       // forward lean around the hip: 0 upright, 80 diving head first
            tailCurl = 0f;
            if (t < SlitherAt) { hip = start; look = approach - start; }
            else if (t < ArriveAt)
            {
                // Slithers to the side of the dais, swaying.
                float k = Mathf.SmoothStep(0f, 1f, (t - SlitherAt) / SlitherSeconds);
                hip = Vector3.Lerp(start, approach, k);
                hip.y = Mathf.Lerp(start.y, groundY, k);
                Vector3 path = Vector3.ProjectOnPlane(approach - start, Vector3.up);
                Vector3 side = Vector3.Cross(Vector3.up, path.sqrMagnitude > .01f ? path.normalized : toDais);
                hip += side * Mathf.Sin(t * 5.5f) * .3f * Mathf.Sin(k * Mathf.PI);
                look = Vector3.Lerp(path.sqrMagnitude > .01f ? path.normalized : toDais, toDais, Mathf.Clamp01((k - .6f) / .4f));
            }
            else if (t < DiveAt)
            {
                // Rears up (the Strike clip) and slams the dais; a small hop back as it gives way.
                hip = approach;
                look = toDais;
                float k = Mathf.Clamp01((t - SmashAt) / DiveDelay);
                if (t >= SmashAt) hip.y += .25f * Mathf.Sin(k * Mathf.PI);
            }
            else
            {
                // Dives into the broken ground head first: leans over, glides onto the hole and sinks, the tail
                // bending to follow her in instead of standing up stiff behind her.
                float k = Mathf.Clamp01((t - DiveAt) / DiveSeconds);
                float glide = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(k / .55f));
                hip = Vector3.Lerp(approach, daisCenter, glide);
                float sink = Mathf.Clamp01((k - .18f) / .82f);
                hip.y = groundY + .35f * Mathf.Sin(Mathf.Clamp01(k / .3f) * Mathf.PI) - DiveDepth * Mathf.Pow(sink, 1.6f);
                look = toDais;
                pitch = 80f * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(k / .4f));
                tailCurl = pitch * .95f;
            }
            Vector3 flat = Vector3.ProjectOnPlane(look, Vector3.up);
            Quaternion yaw = flat.sqrMagnitude > .001f ? Quaternion.LookRotation(flat.normalized) : (facing ? facing.rotation : transform.rotation);
            if (facing)
            {
                Quaternion target = yaw * Quaternion.Euler(pitch, 0f, 0f);
                facing.rotation = t < SlitherAt ? Quaternion.RotateTowards(facing.rotation, target, 300f * Time.deltaTime) : target;
            }
            Quaternion q = facing ? facing.rotation : Quaternion.identity;
            // Lean around the hip, not her feet.
            transform.position = hip + Vector3.up * HipHeight - q * (Vector3.up * HipHeight) - facingOffset;

            if (IsClient && animator)
            {
                if (!rearPlayed && t >= ArriveAt)
                {
                    rearPlayed = true;
                    hitClipUntil = -1f;
                    if (animator.HasState(0, Animator.StringToHash("Base Layer.Strike")))
                        animator.CrossFadeInFixedTime("Base Layer.Strike", .12f, 0, 0f);
                    GameSfx.PlayAt(roarSound, eye ? eye.position : transform.position, roarVolume, Random.Range(.92f, .98f), 5f, 45f);
                }
                if (!divePlayed && t >= DiveAt)
                {
                    divePlayed = true;
                    if (animator.HasState(0, Animator.StringToHash("Base Layer.Move")))
                        animator.CrossFadeInFixedTime("Base Layer.Move", .2f);
                    GameSfx.PlayAt(clawSwipeSound, daisCenter + Vector3.up, 1f, .75f, 5f, 45f);
                }
            }
            if (!smashed && t >= SmashAt) Smash(t - SmashAt);
            if (!revealed && t >= RevealAt)
            {
                // Under the thick of the dust: the ground is torn open by the time she dives into it.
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
                float rest = groundY + chunk.localScale.y * .35f;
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
            float sideSign = ShotSide;
            Vector3 far = daisCenter + backDirection * 10.5f + across * (3.2f * sideSign) + Vector3.up * 4.6f;
            Vector3 near = daisCenter + backDirection * 7.4f + across * (2.2f * sideSign) + Vector3.up * 3.6f;
            float push = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / OutroLength));
            position = Vector3.Lerp(far, near, push);
            Vector3 medusa = vanished ? daisCenter : transform.position + facingOffset + Vector3.up * 1.6f;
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
            if (tailWeight < .01f && tailCurl < .5f) return;
            // While she dives, each joint bends back against her lean (spread along the tail), so it arcs after her.
            Vector3 bendAxis = facing ? facing.right : transform.right;
            float curlEach = -tailCurl / tailBones.Length;
            for (int i = 0; i < tailBones.Length; i++)
            {
                if (!tailBones[i]) continue;
                float along = (i + 1f) / tailBones.Length;
                float angle = Mathf.Sin(tailPhase - i * .95f) * Mathf.Lerp(9f, 20f, along) * tailWeight;
                tailBones[i].rotation = Quaternion.AngleAxis(curlEach, bendAxis) * Quaternion.AngleAxis(angle, Vector3.up) * tailBones[i].rotation;
            }
        }

        // ---------------- solid body: mice cannot walk into or through her ----------------
        // Her body is a static capsule moved by script, so physics alone lets her slide over a mouse (and a mouse
        // squeeze into her). Every client pushes its own mouse out of her capsule, sideways, each physics step.
        private CapsuleCollider bodyCapsule;

        private void FixedUpdate()
        {
            if (!IsSpawned || vanished) return;
            var local = MouseNetworkSession.LocalPlayer;
            if (!local || local.gameObject.scene != gameObject.scene) return;
            if (!bodyCapsule) bodyCapsule = GetComponent<CapsuleCollider>();
            if (!bodyCapsule || !bodyCapsule.enabled) return;

            var mouse = local.transform;
            var mouseCollider = local.GetComponent<Collider>();
            float mouseRadius = mouseCollider ? Mathf.Min(mouseCollider.bounds.extents.x, mouseCollider.bounds.extents.z) : .3f;
            Vector3 axis = bodyCapsule.transform.TransformPoint(bodyCapsule.center);
            float halfHeight = bodyCapsule.height * .5f * bodyCapsule.transform.lossyScale.y;
            if (mouse.position.y > axis.y + halfHeight || mouse.position.y + .6f < axis.y - halfHeight) return;
            float radius = bodyCapsule.radius * Mathf.Max(bodyCapsule.transform.lossyScale.x, bodyCapsule.transform.lossyScale.z) + mouseRadius;
            Vector3 away = Vector3.ProjectOnPlane(mouse.position - axis, Vector3.up);
            float distance = away.magnitude;
            if (distance >= radius) return;
            Vector3 dir = distance > .01f ? away / distance : (facing ? -facing.forward : -transform.forward);
            dir = Vector3.ProjectOnPlane(dir, Vector3.up).normalized;
            Vector3 target = new Vector3(axis.x, mouse.position.y, axis.z) + dir * (radius + .02f);
            var body = local.GetComponent<Rigidbody>();
            if (body)
            {
                body.position = target;
                Vector3 v = body.linearVelocity;
                float inward = Vector3.Dot(v, -dir);
                if (inward > 0f && !body.isKinematic) body.linearVelocity = v + dir * inward;
            }
            mouse.position = target;
        }
    }
}
