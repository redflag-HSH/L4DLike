using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    // 탄피 한 종류의 메시 파티클 (Casings 가 만든다, 각 피어 로컬).
    //   메시 = 길이 1 로 맞춘 탄피(가운데 원점, 길이 축 z) × 실제 길이 — 파티클 크기가 곧 충돌 구 크기라 반지름 비율(지름/길이)로 바닥에 눕는다.
    //   월드 충돌(튕김·감쇠)로 구르다 멈추고, 회전은 속도에 비례(Rotation by Speed)라 멈추면 회전도 멈춘다. 끝 10% 에서 작아지며 사라짐.
    //   많이 쌓이면 수명을 줄여 오래된 것부터 빨리 치운다. 튕길 때(충돌 속도 0.8 m/s 넘게) 소리.
    public class CasingSystem : MonoBehaviour
    {
        const int MaxCasings = 200;
        const float LifeLong = 7f, LifeShort = 2f;

        struct Pending
        {
            public Transform model;
            public Vector3 localPos;
            public Quaternion localRot;
            public Vector3 inherit;
            public float at, scale;
        }

        ParticleSystem _ps;
        CasingType _type;
        float _length;
        SoundDef _sound;
        readonly List<Pending> _pending = new List<Pending>();
        readonly List<ParticleCollisionEvent> _events = new List<ParticleCollisionEvent>(16);

        public int Count => _ps != null ? _ps.particleCount : 0;
        public int Max => MaxCasings;

        public void Init(Mesh mesh, Material mat, float length, float diameter, CasingType type, SoundDef sound)
        {
            _type = type;
            _length = length;
            _sound = sound;
            _ps = gameObject.AddComponent<ParticleSystem>();
            _ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = _ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = 1f;
            main.maxParticles = MaxCasings;
            main.startLifetime = LifeLong;
            main.startSize3D = true;
            main.startRotation3D = true;
            main.scalingMode = ParticleSystemScalingMode.Shape;

            var emission = _ps.emission;
            emission.enabled = false;
            var shape = _ps.shape;
            shape.enabled = false;

            // 회전 = 속도에 비례 (날아갈 때 빙글빙글, 바닥에 멈추면 정지). 두 곡선 사이 무작위 → 탄피마다 방향·세기가 다르다
            var rbs = _ps.rotationBySpeed;
            rbs.enabled = true;
            rbs.separateAxes = true;
            rbs.range = new Vector2(0.15f, 3f);
            AnimationCurve up = AnimationCurve.Linear(0f, 0f, 1f, 1f), down = AnimationCurve.Linear(0f, 0f, 1f, -1f);
            rbs.x = new ParticleSystem.MinMaxCurve(26f, down, up);
            rbs.y = new ParticleSystem.MinMaxCurve(10f, down, up);
            rbs.z = new ParticleSystem.MinMaxCurve(18f, down, up);

            // 월드 충돌: 튕김 + 감쇠 (바닥에 닿을 때마다 감쇠라 굴러가다 금방 멈춘다)
            var col = _ps.collision;
            col.enabled = true;
            col.type = ParticleSystemCollisionType.World;
            col.mode = ParticleSystemCollisionMode.Collision3D;
            col.quality = ParticleSystemCollisionQuality.High;
            col.collidesWith = Layers.EnvironmentMask;
            col.enableDynamicColliders = false;
            col.bounce = new ParticleSystem.MinMaxCurve(0.22f, 0.42f);
            col.dampen = new ParticleSystem.MinMaxCurve(0.35f, 0.6f);
            col.lifetimeLoss = 0f;
            col.minKillSpeed = 0f;
            col.radiusScale = Mathf.Clamp(diameter / Mathf.Max(0.001f, length), 0.1f, 1f);
            col.sendCollisionMessages = sound != null;

            // 끝에서 작아지며 사라짐
            var sol = _ps.sizeOverLifetime;
            sol.enabled = true;
            var shrink = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.9f, 1f), new Keyframe(1f, 0f));
            sol.size = new ParticleSystem.MinMaxCurve(1f, shrink);

            var r = GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = mesh;
            r.sharedMaterial = mat;
            r.alignment = ParticleSystemRenderSpace.World;
            r.enableGPUInstancing = true;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = true;
            _ps.Play();
        }

        public void Eject(Transform model, Vector3 localPos, Quaternion localRot, Vector3 inherit, float delay, float scale)
        {
            if (delay > 0f)
            {
                _pending.Add(new Pending { model = model, localPos = localPos, localRot = localRot, inherit = inherit, at = Time.time + delay, scale = scale });
                return;
            }
            Emit(model.TransformPoint(localPos), model.rotation * localRot, inherit, scale);
        }

        void Update()
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                Pending p = _pending[i];
                if (Time.time < p.at) continue;
                _pending.RemoveAt(i);
                if (p.model == null || !p.model.gameObject.activeInHierarchy) continue;
                Emit(p.model.TransformPoint(p.localPos), p.model.rotation * p.localRot, p.inherit, p.scale);
            }
        }

        void Emit(Vector3 pos, Quaternion rot, Vector3 inherit, float scale)
        {
            if (_ps == null) return;
            // 배출 방향 = 배출구 +x 위주 + 위 조금 + 뒤 조금, 세기·방향은 무작위
            Vector2 speed = _type == CasingType.Shell ? new Vector2(1.6f, 2.5f) : _type == CasingType.Rifle ? new Vector2(2.6f, 3.7f) : new Vector2(2f, 3.1f);
            Vector3 dir = rot * new Vector3(1f, Random.Range(0.25f, 0.65f), Random.Range(-0.45f, -0.1f)).normalized;
            if (inherit.sqrMagnitude > 144f) inherit = inherit.normalized * 12f;
            // 많이 쌓이면 새 탄피도 일찍 사라지게 (오래된 것은 원래 수명대로)
            float fill = _ps.particleCount / (float)MaxCasings;
            float life = Mathf.Lerp(LifeLong, LifeShort, Mathf.Clamp01((fill - 0.4f) / 0.5f)) * Random.Range(0.85f, 1.1f);
            var ep = new ParticleSystem.EmitParams
            {
                position = pos,
                velocity = inherit + dir * Random.Range(speed.x, speed.y),
                rotation3D = new Vector3(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f)),
                startSize3D = Vector3.one * (_length * scale),
                startLifetime = life,
                startColor = Color.white,
                applyShapeToPosition = false,
            };
            _ps.Emit(ep, 1);
        }

        void OnParticleCollision(GameObject other)
        {
            if (_sound == null || _ps == null) return;
            int n = _ps.GetCollisionEvents(other, _events);
            for (int i = 0; i < n; i++)
            {
                float v = _events[i].velocity.magnitude;
                if (v < 0.8f) continue;
                Sfx.Play(_sound, _events[i].intersection, Mathf.Lerp(0.35f, 1f, Mathf.InverseLerp(0.8f, 3.5f, v)), Random.Range(0.93f, 1.08f));
            }
        }
    }
}
