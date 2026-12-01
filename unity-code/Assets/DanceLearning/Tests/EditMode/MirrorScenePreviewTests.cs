using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DanceLearning.Tests.EditMode
{
    /// <summary>編集時の鏡の座標とSceneビューに限定した描画を確認する。</summary>
    public sealed class MirrorScenePreviewTests
    {
        /// <summary>収録アバターの位置が鏡面を挟んで対称になり、鏡枠が4本あることを確認する。</summary>
        [Test]
        public void MainPreviewUsesStudioCenterAndRecordedAvatar()
        {
            var playback = OpenMain();
            Assert.That(playback.TryGetMirrorPreview(out var reflection, out var frame), Is.True);
            var avatar = playback.GetMirrorPreviewAvatars().Single();
            var studio = GameObject.Find("Dance Studio").transform;
            var sourcePosition = studio.InverseTransformPoint(avatar.transform.position);
            var mirrorPosition = studio.InverseTransformPoint(reflection.MultiplyPoint3x4(avatar.transform.position));
            Assert.That(mirrorPosition.x, Is.EqualTo(sourcePosition.x).Within(0.001f));
            Assert.That(mirrorPosition.y, Is.EqualTo(sourcePosition.y).Within(0.001f));
            Assert.That(mirrorPosition.z, Is.EqualTo(-sourcePosition.z).Within(0.001f));
            Assert.That(frame.Count(), Is.EqualTo(4));
            Assert.That(playback.transform.Find("Mirror Plane"), Is.Null);
        }

        /// <summary>頭部モデルの鏡像が編集時のSceneビューだけに描画されることを確認する。</summary>
        [Test]
        public void ReflectionDrawsOnlyForSceneViewCamera()
        {
            var playback = OpenMain();
            Assert.That(playback.TryGetMirrorPreview(out var reflection, out _), Is.True);
            var avatar = playback.GetMirrorPreviewAvatars().Single();
            var headModel = avatar.GetComponentsInChildren<MeshFilter>().Single(filter => filter.name == "Head Model");
            Assert.That(headModel.sharedMesh, Is.Not.Null);
            var renderer = headModel.GetComponent<MeshRenderer>();
            var originalMaterial = renderer.sharedMaterial;
            var originalLayer = headModel.gameObject.layer;
            var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            var cameraObject = new GameObject("Mirror Test Camera");
            var target = new RenderTexture(32, 32, 24);
            var pixel = new Texture2D(1, 1);
            var previousTarget = RenderTexture.active;
            try
            {
                // 反射した頭部の正面を狙い、短い描画距離と専用レイヤーで本体や背景を除外する。
                headModel.gameObject.layer = 31;
                material.SetColor("_BaseColor", Color.magenta);
                material.SetFloat("_Cull", originalMaterial.GetFloat("_Cull"));
                renderer.sharedMaterial = material;

                var camera = cameraObject.AddComponent<Camera>();
                camera.enabled = false;
                camera.cullingMask = 1 << headModel.gameObject.layer;
                camera.nearClipPlane = 0.01f;
                camera.farClipPlane = 0.55f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.targetTexture = target;
                var center = headModel.transform.TransformPoint(headModel.sharedMesh.bounds.center);
                var reflected = reflection.MultiplyPoint3x4(center);
                var forward = reflection.MultiplyVector(headModel.transform.forward);
                var position = reflected + 0.32f * forward;
                camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(reflected - position));

                camera.cameraType = CameraType.Game;
                Assert.That(RenderCenter(camera, target, pixel).r, Is.LessThan(0.1f));
                camera.cameraType = CameraType.SceneView;
                Assert.That(RenderCenter(camera, target, pixel).r, Is.GreaterThan(0.5f));
            }
            finally
            {
                // 頭部と描画先の設定を復元し、検証用のオブジェクトと画像を破棄する。
                headModel.gameObject.layer = originalLayer;
                renderer.sharedMaterial = originalMaterial;
                RenderTexture.active = previousTarget;
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(pixel);
            }
        }

        /// <summary>Mainに設定済みのスタジオと再生コンポーネントを使う。</summary>
        private static DancePlayback OpenMain()
        {
            EditorSceneManager.OpenScene("Assets/DanceLearning/Scenes/Main.unity");
            return Object.FindAnyObjectByType<DancePlayback>();
        }

        /// <summary>カメラで描画し、画像中央の1ピクセルを読み取る。</summary>
        private static Color RenderCenter(Camera camera, RenderTexture target, Texture2D pixel)
        {
            camera.Render();
            RenderTexture.active = target;
            pixel.ReadPixels(new Rect(16, 16, 1, 1), 0, 0);
            return pixel.GetPixel(0, 0);
        }
    }
}
