using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace DanceLearning
{
    /// <summary>操作に使う右手のレイを、ワールド空間の細い線と先端の点で表示する。</summary>
    internal sealed class ControllerAimVisual : IDisposable
    {
        internal const float MaximumDistance = 8f;
        private static readonly Color AimColor = new(0.51f, 0.90f, 1f);
        private static readonly Color PanelColor = new(0.55f, 1f, 0.76f);

        private readonly LineRenderer beam;
        private readonly LineRenderer tip;
        private readonly Material material;

        internal ControllerAimVisual(Transform parent)
        {
            // ProjectSettingsに含まれる標準のスプライトシェーダーを使い、Playerでも同じ色で表示する。
            material = new Material(Shader.Find("Sprites/Default"));
            beam = CreateLine("Right Controller Aim", parent, 0.004f);
            tip = CreateLine("Aim Tip", beam.transform, 0.02f);
            tip.numCapVertices = 6;
            Hide();
        }

        /// <summary>操作パネルを優先し、それ以外は最初に当たる面か最大距離に先端を置く。</summary>
        internal void Show(Ray ray, PlaybackControls controls, Vector3 viewRight)
        {
            var onPanel = controls.TryGetPanelHit(ray, out var panelPoint);
            var point = onPanel ? panelPoint : GetWorldEnd(ray);
            // パネルや壁と描画が重ならないよう、見える先端をレイの手前に少し寄せる。
            point -= ray.direction * 0.003f;
            beam.SetPosition(0, ray.origin);
            beam.SetPosition(1, point);
            tip.SetPosition(0, point - viewRight * 0.001f);
            tip.SetPosition(1, point + viewRight * 0.001f);
            var color = onPanel ? PanelColor : AimColor;
            beam.startColor = beam.endColor = tip.startColor = tip.endColor = color;
            beam.gameObject.SetActive(true);
        }

        /// <summary>パネル以外を指したときは、トリガー用コライダーを除いた手前の面に合わせる。</summary>
        private static Vector3 GetWorldEnd(Ray ray)
        {
            return Physics.Raycast(ray, out var hit, MaximumDistance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore) ? hit.point : ray.GetPoint(MaximumDistance);
        }

        private LineRenderer CreateLine(string objectName, Transform parent, float width)
        {
            var line = new GameObject(objectName).AddComponent<LineRenderer>();
            line.transform.SetParent(parent, false);
            line.sharedMaterial = material;
            line.widthMultiplier = width;
            line.positionCount = 2;
            line.useWorldSpace = true;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        /// <summary>追跡が途切れたら、線と先端の両方を隠す。</summary>
        internal void Hide()
        {
            if (beam != null)
                beam.gameObject.SetActive(false);
        }

        /// <summary>生成した表示とマテリアルを片付ける。</summary>
        public void Dispose()
        {
            if (beam != null)
                UnityEngine.Object.Destroy(beam.gameObject);
            UnityEngine.Object.Destroy(material);
        }
    }
}
