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

        /// <summary>元のアバターが映らない構図で、鏡像がSceneビューのカメラだけに映ることを確認する。</summary>
        [Test]
        public void ReflectionDrawsOnlyForSceneViewCamera()
        {
            var playback = OpenMain();
            Assert.That(playback.TryGetMirrorPreview(out var reflection, out _), Is.True);
            var avatar = playback.GetMirrorPreviewAvatars().Single();
            var probe = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            var cameraObject = new GameObject("Mirror Test Camera");
            var target = new RenderTexture(32, 32, 24);
            var pixel = new Texture2D(1, 1);
            var previousTarget = RenderTexture.active;
            try
            {
                // 検証用の立方体だけをカメラの描画レイヤーに置き、カメラは鏡面側から鏡像を見る。
                probe.layer = 31;
                probe.transform.SetParent(avatar.transform);
                var studio = GameObject.Find("Dance Studio").transform;
                probe.transform.position = studio.TransformPoint(new Vector3(0, 1, -2));
                probe.transform.localScale = Vector3.one;
                material.SetColor("_BaseColor", Color.magenta);
                probe.GetComponent<Renderer>().sharedMaterial = material;

                var camera = cameraObject.AddComponent<Camera>();
                camera.enabled = false;
                camera.cullingMask = 1 << probe.layer;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.targetTexture = target;
                var position = studio.TransformPoint(new Vector3(0, 1, 0));
                var reflected = reflection.MultiplyPoint3x4(probe.transform.position);
                camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(reflected - position));

                camera.cameraType = CameraType.Game;
                Assert.That(RenderCenter(camera, target, pixel).r, Is.LessThan(0.1f));
                camera.cameraType = CameraType.SceneView;
                Assert.That(RenderCenter(camera, target, pixel).r, Is.GreaterThan(0.5f));
            }
            finally
            {
                // 描画先を復元し、検証用のオブジェクトと画像を破棄する。
                RenderTexture.active = previousTarget;
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(probe);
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
