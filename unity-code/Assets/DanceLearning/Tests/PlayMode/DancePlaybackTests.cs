using System.Collections;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem.XR;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace DanceLearning.Tests
{
    /// <summary>単体・複数アバターのモーションと楽曲、鏡像、視点と床面の切り替えを確認する。</summary>
    public sealed class DancePlaybackTests
    {
        /// <summary>アバターの親の音源が再生入力で始まり、モーションの終了で止まることを確認する。</summary>
        [UnityTest]
        public IEnumerator PlayRecordingControlsSharedMusic()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            var playback = Object.FindAnyObjectByType<DancePlayback>();
            // アバターの表示名に依存せず、共通の楽曲を管理する再生ルートから音源を取得する。
            var musicSource = playback.GetComponent<AudioSource>();
            Assert.That(musicSource, Is.Not.Null);
            var recordingMusic = musicSource.clip;
            Assert.That(recordingMusic, Is.Not.Null);
            Assert.That(recordingMusic.name, Is.EqualTo("MCPM_20261124_134702"));
            Assert.That(musicSource.playOnAwake, Is.False);
            Assert.That(musicSource.loop, Is.False);
            Assert.That(musicSource.spatialBlend, Is.Zero);
            Assert.That(musicSource.isPlaying, Is.False);

            // 終了前に音源が自然に止まらないよう、テストでは長い無音クリップを使用する。
            var music = AudioClip.Create("Test Music", 120 * 8000, 1, 8000, false);
            var originalTimeScale = Time.timeScale;
            var playButton = GameObject.Find("Play Recording").GetComponent<Button>();
            try
            {
                musicSource.clip = music;
                playButton.onClick.Invoke();
                Assert.That(playback.IsPlaying, Is.True);
                Assert.That(musicSource.isPlaying, Is.True);

                Time.timeScale = 10;
                var deadline = Time.realtimeSinceStartup + 20;
                while (playback.IsPlaying && Time.realtimeSinceStartup < deadline)
                    yield return null;

                Assert.That(playback.IsPlaying, Is.False);
                Assert.That(musicSource.isPlaying, Is.False);
                playButton.onClick.Invoke();
                Assert.That(musicSource.isPlaying, Is.True);
                playback.enabled = false;
                Assert.That(musicSource.isPlaying, Is.False);
            }
            finally
            {
                Time.timeScale = originalTimeScale;
                musicSource.Stop();
                musicSource.clip = recordingMusic;
                Object.Destroy(music);
            }
        }

#if UNITY_EDITOR
        /// <summary>Render Texture表示中の画角、視点と操作UIの追従、直接表示への復帰を確認する。</summary>
        [UnityTest]
        public IEnumerator RenderTextureViewKeepsPlaybackControlsAndRestoresDirectView()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            var xrCamera = Camera.main;
            xrCamera.GetComponent<TrackedPoseDriver>().enabled = false;
            var view = xrCamera.GetComponent<RenderTextureView>();
            var settings = new SerializedObject(view);
            var useRenderTexture = settings.FindProperty("useRenderTexture");
            var fieldOfView = settings.FindProperty("verticalFieldOfView");
            var originalMask = xrCamera.cullingMask;
            var originalClearFlags = xrCamera.clearFlags;
            var originalBackground = xrCamera.backgroundColor;
            var originalFieldOfView = xrCamera.fieldOfView;
            Assert.That(useRenderTexture.boolValue, Is.False);
            Assert.That(xrCamera.transform.Find("Render Texture Camera"), Is.Null);

            useRenderTexture.boolValue = true;
            fieldOfView.floatValue = 45f;
            settings.ApplyModifiedProperties();
            yield return null;
            yield return null;

            var capture = xrCamera.transform.Find("Render Texture Camera").GetComponent<Camera>();
            var screen = xrCamera.transform.Find("Render Texture Screen").GetComponent<RawImage>();
            var texture = capture.targetTexture;
            var uiMask = LayerMask.GetMask("UI");
            Assert.That(texture.IsCreated(), Is.True);
            Assert.That(screen.texture, Is.SameAs(texture));
            Assert.That(screen.raycastTarget, Is.False);
            Assert.That(capture.stereoTargetEye, Is.EqualTo(StereoTargetEyeMask.None));
            Assert.That(capture.cullingMask, Is.EqualTo(originalMask & ~uiMask));
            Assert.That(xrCamera.cullingMask, Is.EqualTo(uiMask));
            Assert.That(xrCamera.targetTexture, Is.Null);
            Assert.That(xrCamera.fieldOfView, Is.EqualTo(originalFieldOfView));
            Assert.That(capture.fieldOfView, Is.EqualTo(45f));
            var sample = new Vector3(0f, 1f, 2f);
            Assert.That(capture.WorldToViewportPoint(capture.transform.TransformPoint(sample)).y, Is.GreaterThan(1f));

            fieldOfView.floatValue = 90f;
            settings.ApplyModifiedProperties();
            yield return null;
            yield return null;
            Assert.That(capture.targetTexture, Is.SameAs(texture));
            Assert.That(capture.fieldOfView, Is.EqualTo(90f));
            Assert.That(capture.WorldToViewportPoint(capture.transform.TransformPoint(sample)).y, Is.EqualTo(0.75f).Within(0.001f));
            yield return AssertTextureAppearsOnScreen(xrCamera, capture);

            Canvas.ForceUpdateCanvases();
            var playback = Object.FindAnyObjectByType<DancePlayback>();
            var viewpointButton = GameObject.Find("Switch Viewpoint").GetComponent<Button>();
            var floorButton = GameObject.Find("Switch Floor").GetComponent<Button>();
            // 視点ボタンを順に押し、3つの視点すべてで撮影カメラが追従するか確認する。
            foreach (var label in new[] { "Third Person  (B)", "Mirror  (B)", "First Person  (B)" })
            {
                ClickButton(viewpointButton, xrCamera);
                Assert.That(viewpointButton.GetComponentInChildren<Text>().text, Is.EqualTo(label));
                Assert.That(Vector3.Distance(capture.transform.position, xrCamera.transform.position), Is.LessThan(0.001f));
                Assert.That(Quaternion.Angle(capture.transform.rotation, xrCamera.transform.rotation), Is.LessThan(0.1f));
            }

            ClickButton(floorButton, xrCamera);
            Assert.That(floorButton.GetComponentInChildren<Text>().text, Is.EqualTo("Oak  (X)"));
            ClickButton(GameObject.Find("Play Recording").GetComponent<Button>(), xrCamera);
            Assert.That(playback.IsPlaying, Is.True);
            var count = floorButton.transform.Find("Beat Count");
            Assert.That(count.gameObject.layer, Is.EqualTo(floorButton.gameObject.layer));
            Assert.That(count.GetComponentInChildren<TextMeshProUGUI>().gameObject.layer, Is.EqualTo(floorButton.gameObject.layer));

            useRenderTexture.boolValue = false;
            settings.ApplyModifiedProperties();
            yield return null;
            yield return null;
            Assert.That(playback.IsPlaying, Is.True);
            Assert.That(xrCamera.transform.Find("Render Texture Camera"), Is.Null);
            Assert.That(xrCamera.transform.Find("Render Texture Screen"), Is.Null);
            Assert.That(xrCamera.cullingMask, Is.EqualTo(originalMask));
            Assert.That(xrCamera.clearFlags, Is.EqualTo(originalClearFlags));
            Assert.That(xrCamera.backgroundColor, Is.EqualTo(originalBackground));
        }

        /// <summary>撮影映像の目印がXRカメラの出力に届くことをピクセルで確認する。</summary>
        private static IEnumerator AssertTextureAppearsOnScreen(Camera xrCamera, Camera capture)
        {
            var output = new RenderTexture(320, 180, 24);
            var pixel = new Texture2D(1, 1);
            var captureMask = capture.cullingMask;
            var captureBackground = capture.backgroundColor;
            try
            {
                // 撮影側の背景だけをマゼンタにして、スクリーン中央で識別できるようにする。
                capture.cullingMask = 0;
                capture.backgroundColor = Color.magenta;
                xrCamera.targetTexture = output;
                yield return null;
                yield return null;

                var previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = output;
                    pixel.ReadPixels(new Rect(output.width / 2, output.height / 2, 1, 1), 0, 0);
                    var color = pixel.GetPixel(0, 0);
                    Assert.That(color.r, Is.GreaterThan(0.8f));
                    Assert.That(color.g, Is.LessThan(0.2f));
                    Assert.That(color.b, Is.GreaterThan(0.8f));
                }
                finally
                {
                    RenderTexture.active = previous;
                }
            }
            finally
            {
                capture.cullingMask = captureMask;
                capture.backgroundColor = captureBackground;
                xrCamera.targetTexture = null;
                output.Release();
                Object.Destroy(output);
                Object.Destroy(pixel);
            }
        }

        /// <summary>再生ボタンで曲を開始し、床面切り替えボタンの下にある数字が音源に追従することを確認する。</summary>
        [UnityTest]
        public IEnumerator BeatCountFollowsMusicAndRestarts()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            var playback = Object.FindAnyObjectByType<DancePlayback>();
            var musicSource = playback.GetComponent<AudioSource>();
            var originalClip = musicSource.clip;
            var originalTimeScale = Time.timeScale;
            const int sampleRate = 8000;
            var music = AudioClip.Create("Beat Count Test Music", 16 * sampleRate, 1, sampleRate, false);
            var camera = Camera.main;
            var playButton = GameObject.Find("Play Recording").GetComponent<Button>();
            var viewpointButton = GameObject.Find("Switch Viewpoint").GetComponent<Button>();
            var floorButtonRect = (RectTransform)GameObject.Find("Switch Floor").transform;
            camera.GetComponent<TrackedPoseDriver>().enabled = false;
            yield return null;
            Canvas.ForceUpdateCanvases();

            try
            {
                musicSource.clip = music;
                SetBeatSettings(playback, 120f, 7);
                Assert.That(floorButtonRect.Find("Beat Count"), Is.Null);

                ClickButton(playButton, camera);
                var panel = (RectTransform)floorButtonRect.Find("Beat Count");
                Assert.That(panel, Is.Not.Null);
                var label = panel.GetComponentInChildren<TextMeshProUGUI>();
                Assert.That(label.canvas, Is.SameAs(floorButtonRect.GetComponentInParent<Canvas>()));
                Assert.That(label.text, Is.EqualTo("7"));

                // 各視点で、パネルの四隅がボタンの下にあり、描画範囲に収まることを確認する。
                var corners = new Vector3[4];
                for (var view = 0; view < 3; view++)
                {
                    panel.GetWorldCorners(corners);
                    foreach (var corner in corners)
                    {
                        var viewport = camera.WorldToViewportPoint(corner);
                        Assert.That(floorButtonRect.InverseTransformPoint(corner).y, Is.LessThan(floorButtonRect.rect.yMin));
                        Assert.That(viewport.x, Is.InRange(0f, 1f));
                        Assert.That(viewport.y, Is.InRange(0f, 1f));
                        Assert.That(viewport.z, Is.GreaterThan(0f));
                    }
                    viewpointButton.onClick.Invoke();
                    yield return null;
                }

                // 曲内のサンプル位置を直接進め、モーションの経過時刻と独立して切り替わることを確認する。
                musicSource.timeSamples = sampleRate * 5 / 4;
                yield return null;
                yield return null;
                Assert.That(label.text, Is.EqualTo("1"));

                musicSource.timeSamples = music.samples - sampleRate / 8;
                var audioDeadline = Time.realtimeSinceStartup + 5f;
                while (panel.gameObject.activeSelf && Time.realtimeSinceStartup < audioDeadline)
                    yield return null;
                Assert.That(panel.gameObject.activeSelf, Is.False);

                Time.timeScale = 20f;
                var playbackDeadline = Time.realtimeSinceStartup + 20f;
                while (playback.IsPlaying && Time.realtimeSinceStartup < playbackDeadline)
                    yield return null;
                Assert.That(playback.IsPlaying, Is.False);
                Time.timeScale = originalTimeScale;

                ClickButton(playButton, camera);
                Assert.That(panel.gameObject.activeSelf, Is.True);
                Assert.That(label.text, Is.EqualTo("7"));
                playback.enabled = false;
                Assert.That(panel.gameObject.activeSelf, Is.False);
            }
            finally
            {
                Time.timeScale = originalTimeScale;
                musicSource.Stop();
                musicSource.clip = originalClip;
                Object.Destroy(music);
            }
        }

        /// <summary>BPMが未設定の場合と音源がない場合は、モーション再生中もカウントを表示しない。</summary>
        [UnityTest]
        public IEnumerator BeatCountRequiresBpmAndMusic()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            var playback = Object.FindAnyObjectByType<DancePlayback>();
            var musicSource = playback.GetComponent<AudioSource>();
            var floorButton = GameObject.Find("Switch Floor").transform;

            SetBeatSettings(playback, 0f, 1);
            playback.PlayFromStart();
            yield return null;
            Assert.That(playback.IsPlaying, Is.True);
            Assert.That(musicSource.isPlaying, Is.True);
            Assert.That(floorButton.Find("Beat Count"), Is.Null);

            playback.enabled = false;
            SetBeatSettings(playback, 120f, 1);
            musicSource.clip = null;
            playback.enabled = true;
            playback.PlayFromStart();
            yield return null;
            Assert.That(playback.IsPlaying, Is.True);
            Assert.That(floorButton.Find("Beat Count"), Is.Null);
        }

        /// <summary>Audio SourceのInspectorと同じシリアライズ項目にテスト用の拍設定を書き込む。</summary>
        private static void SetBeatSettings(DancePlayback playback, float bpm, int startCount)
        {
            using var settings = new SerializedObject(playback);
            settings.FindProperty("bpm").floatValue = bpm;
            settings.FindProperty("startCount").intValue = startCount;
            settings.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>変更済みの形状から鏡面を作り、奥行きの中央と床材切り替えを確認する。</summary>
        [UnityTest]
        public IEnumerator ResizedStudioCentersMirrorAndPreservesCheckerFloor()
        {
            // シーンを読み直し、縮小・拡大の両方を新しい再生コンポーネントで確認する。
            foreach (var depth in new[] { 8f, 20f })
            {
                yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
                var original = Object.FindAnyObjectByType<DancePlayback>();
                original.enabled = false;
                var studio = GameObject.Find("Dance Studio").transform;
                studio.gameObject.SetActive(false);
                var floor = studio.Find("Floor");
                var ceiling = studio.Find("Ceiling");
                var front = studio.Find("Walls/Front Wall");
                var back = studio.Find("Walls/Back Wall");
                // 再生開始前に編集済みのTransformが読み込まれた状態を作る。
                floor.localScale = new Vector3(12.4f, floor.localScale.y, depth + 0.4f);
                ceiling.localScale = new Vector3(12.4f, ceiling.localScale.y, depth + 0.4f);
                front.localPosition = new Vector3(0f, front.localPosition.y, depth * 0.5f + 0.1f);
                back.localPosition = new Vector3(0f, back.localPosition.y, -depth * 0.5f - 0.1f);
                studio.gameObject.SetActive(true);
                Physics.SyncTransforms();

                var session = new GameObject("Test Resized Studio Playback");
                session.SetActive(false);
                try
                {
                    session.transform.SetPositionAndRotation(original.transform.position, original.transform.rotation);
                    var playback = session.AddComponent<DancePlayback>();
                    EditorUtility.CopySerialized(original, playback);
                    playback.enabled = true;
                    session.SetActive(true);

                    var plane = session.transform.Find("Mirror Plane");
                    var frontEdge = front.GetComponent<BoxCollider>().bounds.min.z;
                    var backEdge = back.GetComponent<BoxCollider>().bounds.max.z;
                    Assert.That(frontEdge - plane.position.z, Is.EqualTo(depth * 0.5f).Within(0.001f));
                    Assert.That(plane.position.z - backEdge, Is.EqualTo(depth * 0.5f).Within(0.001f));

                    var renderer = floor.GetComponent<MeshRenderer>();
                    var properties = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(properties);
                    var mapTransform = properties.GetVector("_BaseMap_ST");
                    Assert.That(mapTransform.y, Is.EqualTo(depth + 0.4f).Within(0.001f));
                    playback.ToggleFloor();
                    Assert.That(renderer.sharedMaterial.name, Is.EqualTo("Oak Floor"));
                    Assert.That(renderer.HasPropertyBlock(), Is.False);
                    playback.ToggleFloor();
                    Assert.That(renderer.sharedMaterial.name, Is.EqualTo("Checker Floor"));
                    renderer.GetPropertyBlock(properties);
                    Assert.That(properties.GetVector("_BaseMap_ST"), Is.EqualTo(mapTransform));
                }
                finally
                {
                    Object.Destroy(session);
                }
            }
        }

        /// <summary>テスト用の2体が同じ時刻で動き、最後の1体が止まるまで楽曲が続くことを確認する。</summary>
        [UnityTest]
        public IEnumerator SharedPlaybackSamplesEachAvatarAndMirrorUntilLongestClipEnds()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            var original = Object.FindAnyObjectByType<DancePlayback>();
            original.enabled = false;
            var session = new GameObject("Test Dance Playback");
            session.SetActive(false);
            var shortClip = CreateLinearClip(0.5f, 1);
            var longClip = CreateLinearClip(1.5f, 6);
            var originalCaptureDeltaTime = Time.captureDeltaTime;
            try
            {
                // Mainの操作とスタジオを使い、シーンには保存しない2組の設定で新しい再生を開始する。
                var shortAvatar = CreateTestAvatar(session.transform, 0, out var eyes);
                var longAvatar = CreateTestAvatar(session.transform, 1, out _);
                var musicSource = session.AddComponent<AudioSource>();
                musicSource.playOnAwake = false;
                musicSource.clip = original.GetComponent<AudioSource>().clip;
                var playback = session.AddComponent<DancePlayback>();
                EditorUtility.CopySerialized(original, playback);
                var settings = new SerializedObject(playback);
                settings.FindProperty("eyes").objectReferenceValue = eyes;
                var recordings = settings.FindProperty("recordings");
                recordings.arraySize = 2;
                SetRecording(recordings.GetArrayElementAtIndex(0), shortAvatar, shortClip);
                SetRecording(recordings.GetArrayElementAtIndex(1), longAvatar, longClip);
                settings.ApplyModifiedPropertiesWithoutUndo();
                playback.enabled = true;
                session.SetActive(true);

                var mirrorSpace = session.transform.Find("Mirror Plane/Reflection Space/Reflected Playback Space");
                Assert.That(mirrorSpace.childCount, Is.EqualTo(2));
                playback.ToggleViewpoint();
                playback.ToggleViewpoint();
                Assert.That(shortAvatar.GetComponent<MeshRenderer>().forceRenderingOff, Is.True);
                Assert.That(longAvatar.GetComponent<MeshRenderer>().forceRenderingOff, Is.True);

                Time.captureDeltaTime = 0.125f;
                playback.PlayFromStart();
                Assert.That(musicSource.isPlaying, Is.True);
                // 各フレームで長いクリップの位置から時刻を読み、短いクリップと両方の鏡像を照合する。
                var heldFinalPoseDuringPlayback = false;
                for (var frame = 0; frame < 20 && playback.IsPlaying; frame++)
                {
                    yield return null;
                    var longPosition = longAvatar.transform.localPosition.x;
                    var shortPosition = shortAvatar.transform.localPosition.x;
                    Assert.That(shortPosition, Is.EqualTo(Mathf.Min(longPosition / 2, 1)).Within(0.001f));
                    Assert.That(mirrorSpace.GetChild(0).localPosition.x, Is.EqualTo(shortPosition).Within(0.001f));
                    Assert.That(mirrorSpace.GetChild(1).localPosition.x, Is.EqualTo(longPosition).Within(0.001f));
                    if (longPosition > 2 && playback.IsPlaying)
                    {
                        Assert.That(musicSource.isPlaying, Is.True);
                        heldFinalPoseDuringPlayback = true;
                    }
                }

                Assert.That(heldFinalPoseDuringPlayback, Is.True);
                Assert.That(playback.IsPlaying, Is.False);
                Assert.That(musicSource.isPlaying, Is.False);
                Assert.That(longAvatar.transform.localPosition.x, Is.EqualTo(6).Within(0.001f));
                playback.ToggleViewpoint();
                Assert.That(shortAvatar.GetComponent<MeshRenderer>().forceRenderingOff, Is.False);
                Assert.That(longAvatar.GetComponent<MeshRenderer>().forceRenderingOff, Is.False);
                playback.PlayFromStart();
                Assert.That(shortAvatar.transform.localPosition.x, Is.Zero);
                Assert.That(longAvatar.transform.localPosition.x, Is.Zero);
            }
            finally
            {
                Time.captureDeltaTime = originalCaptureDeltaTime;
                Object.Destroy(session);
                Object.Destroy(shortClip);
                Object.Destroy(longClip);
            }
        }

        /// <summary>共通時刻から位置を求められる、テスト用の直線移動を作る。</summary>
        private static AnimationClip CreateLinearClip(float duration, float endPosition)
        {
            var clip = new AnimationClip { legacy = true, wrapMode = WrapMode.ClampForever };
            clip.SetCurve("", typeof(Transform), "localPosition.x", AnimationCurve.Linear(0, 0, duration, endPosition));
            return clip;
        }

        /// <summary>テスト用アバターを別々の立ち位置に置き、視点確認用の頭と目を用意する。</summary>
        private static GameObject CreateTestAvatar(Transform parent, float depth, out Transform eyes)
        {
            var avatar = new GameObject("Test Avatar", typeof(MeshRenderer));
            avatar.transform.SetParent(parent, false);
            avatar.transform.localPosition = new Vector3(0, 0, depth);
            var head = new GameObject("Head").transform;
            head.SetParent(avatar.transform, false);
            head.localPosition = Vector3.up * 1.6f;
            eyes = new GameObject("Eyes").transform;
            eyes.SetParent(head, false);
            return avatar;
        }

        /// <summary>Inspectorと同じシリアライズ項目にアバターとクリップを登録する。</summary>
        private static void SetRecording(SerializedProperty recording, GameObject avatar, AnimationClip clip)
        {
            recording.FindPropertyRelative("avatar").objectReferenceValue = avatar;
            recording.FindPropertyRelative("clip").objectReferenceValue = clip;
        }
#endif

        /// <summary>操作パネルの中心が右上にあり、全ボタンがカメラの描画範囲に収まることを確認する。</summary>
        [UnityTest]
        public IEnumerator MainShowsPlaybackControlsInUpperRight()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            Canvas.ForceUpdateCanvases();

            var panel = GameObject.Find("Playback UI").GetComponent<Canvas>();
            var camera = panel.worldCamera;
            var center = camera.WorldToViewportPoint(panel.transform.position);
            Assert.That(center.x, Is.GreaterThan(0.5f));
            Assert.That(center.y, Is.GreaterThan(0.5f));

            var corners = new Vector3[4];
            // 各ボタンの四隅をViewport座標で確認し、画面端での見切れを検出する。
            foreach (var button in panel.GetComponentsInChildren<Button>())
            {
                ((RectTransform)button.transform).GetWorldCorners(corners);
                foreach (var corner in corners)
                {
                    var point = camera.WorldToViewportPoint(corner);
                    Assert.That(point.x, Is.InRange(0f, 1f), button.name);
                    Assert.That(point.y, Is.InRange(0.5f, 1f), button.name);
                }
            }
        }

        /// <summary>市松模様で起動し、再生中も同じ床と視点で木目と市松模様を切り替えられることを確認する。</summary>
        [UnityTest]
        public IEnumerator FloorButtonSwitchesMaterialsWithoutChangingPlaybackOrViewpoint()
        {
            const string scenePath = "Assets/DanceLearning/Scenes/Main.unity";
            yield return SceneManager.LoadSceneAsync(scenePath);
            var playback = Object.FindAnyObjectByType<DancePlayback>();
            var camera = Camera.main;
            var floor = GameObject.Find("Dance Studio").transform.Find("Floor");
            var renderer = floor.GetComponent<MeshRenderer>();
            var collider = floor.GetComponent<BoxCollider>();
            var originalBounds = collider.bounds;
            var checker = renderer.sharedMaterial;
            var floorButton = GameObject.Find("Switch Floor").GetComponent<Button>();
            var floorLabel = floorButton.GetComponentInChildren<Text>();
            var viewpointButton = GameObject.Find("Switch Viewpoint").GetComponent<Button>();
            var viewpointLabel = viewpointButton.GetComponentInChildren<Text>();
            // HMD入力を止め、カメラとCanvasが初期化されてからクリックする。
            camera.GetComponent<TrackedPoseDriver>().enabled = false;
            yield return new WaitForSeconds(0.1f);
            Canvas.ForceUpdateCanvases();

            Assert.That(checker.name, Is.EqualTo("Checker Floor"));
            Assert.That(floorLabel.text, Is.EqualTo("Checker  (X)"));
            ClickButton(floorButton, camera);
            Assert.That(renderer.sharedMaterial.name, Is.EqualTo("Oak Floor"));
            Assert.That(floorLabel.text, Is.EqualTo("Oak  (X)"));
            Assert.That(playback.IsPlaying, Is.False);

            // 再生と三人称視点が有効な状態でクリックし、切り替え直後の姿勢と視点を比較する。
            ClickButton(GameObject.Find("Play Recording").GetComponent<Button>(), camera);
            ClickButton(viewpointButton, camera);
            yield return null;
            var eyes = playback.transform.GetChild(0).GetComponentsInChildren<Transform>().Single(item => item.name == "Eyes");
            var pose = eyes.position;
            var cameraPosition = camera.transform.position;
            var cameraRotation = camera.transform.rotation;
            ClickButton(floorButton, camera);
            Assert.That(renderer.sharedMaterial, Is.SameAs(checker));
            Assert.That(floorLabel.text, Is.EqualTo("Checker  (X)"));
            Assert.That(viewpointLabel.text, Is.EqualTo("Third Person  (B)"));
            Assert.That(playback.IsPlaying, Is.True);
            Assert.That(eyes.position, Is.EqualTo(pose));
            Assert.That(camera.transform.position, Is.EqualTo(cameraPosition));
            Assert.That(camera.transform.rotation, Is.EqualTo(cameraRotation));
            Assert.That(collider.bounds, Is.EqualTo(originalBounds));

            // 木目の状態でシーンを読み直し、市松模様で起動することを確認する。
            ClickButton(floorButton, camera);
            Assert.That(renderer.sharedMaterial.name, Is.EqualTo("Oak Floor"));
            yield return SceneManager.LoadSceneAsync(scenePath);
            var reloadedFloor = GameObject.Find("Dance Studio").transform.Find("Floor");
            Assert.That(reloadedFloor.GetComponent<MeshRenderer>().sharedMaterial, Is.SameAs(checker));
        }

        /// <summary>操作前は静止し、ボタンを押すとモーションが進み、目の位置がカメラに反映される。</summary>
        [UnityTest]
        public IEnumerator MainPlaysRecordingFromButtonAndTracksEyes()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            var playback = Object.FindAnyObjectByType<DancePlayback>();
            Assert.That(playback, Is.Not.Null);
            // EditorはAnimatorなしでも姿勢を適用できるため、Playerに必要な構成を明示的に確認する。
            var avatar = playback.transform.GetChild(0);
            Assert.That(avatar.GetComponent<Animator>(), Is.Not.Null);
            var eyes = avatar.GetComponentsInChildren<Transform>().Single(item => item.name == "Eyes");
            var button = GameObject.Find("Play Recording").GetComponent<Button>();
            var cameras = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None);
            var camera = cameras.Single(item => item.isActiveAndEnabled && item.CompareTag("MainCamera"));
            Assert.That(camera.GetComponent<TrackedPoseDriver>().trackingType,
                Is.EqualTo(TrackedPoseDriver.TrackingType.RotationAndPosition));
            Assert.That(playback.GetComponentsInChildren<MeshRenderer>(), Is.Not.Empty);

            Assert.That(button, Is.Not.Null);
            Assert.That(playback.IsPlaying, Is.False);
            var startPosition = eyes.position;
            var startRotation = eyes.rotation;
            var studio = GameObject.Find("Dance Studio").transform;
            var floor = studio.Find("Floor").GetComponent<BoxCollider>();
            Assert.That(startPosition.y - floor.bounds.max.y, Is.InRange(1.0f, 2.0f),
                "The starting pose should put the avatar's eyes above the studio floor.");
            yield return new WaitForSeconds(0.2f);
            Assert.That(Vector3.Distance(eyes.position, startPosition), Is.LessThan(0.001f));
            AssertCameraAtEyes(camera, eyes);

            ClickButton(button, camera);
            Assert.That(playback.IsPlaying, Is.True);
            Assert.That(button.gameObject.activeSelf, Is.False);

            var deadline = Time.realtimeSinceStartup + 25;
            var moved = false;
            var eyeBounds = new Bounds(studio.InverseTransformPoint(startPosition), Vector3.zero);
            var originalTimeScale = Time.timeScale;
            try
            {
                Time.timeScale = 5;
                // テスト中だけ時間を速め、各フレームの追従をクリップの最後まで確認する。
                while (playback.IsPlaying && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                    AssertCameraAtEyes(camera, eyes);
                    eyeBounds.Encapsulate(studio.InverseTransformPoint(eyes.position));
                    moved |= Vector3.Distance(startPosition, eyes.position) > 0.01f ||
                        Quaternion.Angle(startRotation, eyes.rotation) > 1;
                }
            }
            finally
            {
                Time.timeScale = originalTimeScale;
            }

            Assert.That(moved, Is.True);
            var ceiling = studio.Find("Ceiling").GetComponent<BoxCollider>();
            var ceilingHeight = studio.InverseTransformPoint(ceiling.bounds.min).y;
            Assert.That(eyeBounds.min.x >= -6 && eyeBounds.max.x <= 6 &&
                eyeBounds.min.y >= 0 && eyeBounds.max.y <= ceilingHeight &&
                eyeBounds.min.z >= -8 && eyeBounds.max.z <= 8, Is.True,
                $"The first-person view should stay inside the studio. Eye range: {eyeBounds.min:F3} to {eyeBounds.max:F3}.");
            Assert.That(playback.IsPlaying, Is.False);
            Assert.That(button.gameObject.activeSelf, Is.True);
            button.onClick.Invoke();
            Assert.That(playback.IsPlaying, Is.True);
            Assert.That(Vector3.Distance(eyes.position, startPosition), Is.LessThan(0.001f));
            Assert.That(Quaternion.Angle(eyes.rotation, startRotation), Is.LessThan(0.1f));
        }

        /// <summary>再生中に視点を切り替え、各視点の位置と回転が正しく切り替わることを確認する。</summary>
        [UnityTest]
        public IEnumerator MainSwitchesViewpointDuringPlayback()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            var playback = Object.FindAnyObjectByType<DancePlayback>();
            var eyes = playback.transform.GetChild(0).GetComponentsInChildren<Transform>()
                .Single(item => item.name == "Eyes");
            var camera = Camera.main;
            var playButton = GameObject.Find("Play Recording").GetComponent<Button>();
            var viewpointButton = GameObject.Find("Switch Viewpoint").GetComponent<Button>();
            var label = viewpointButton.GetComponentInChildren<Text>();
            Assert.That(label.text, Is.EqualTo("First Person  (B)"));

            // 実機の代わりに追跡ドライバーが書き込むローカル姿勢を再現する。
            camera.GetComponent<TrackedPoseDriver>().enabled = false;
            var hmdRotation = Quaternion.Euler(17, 42, -11);
            camera.transform.SetLocalPositionAndRotation(new Vector3(0.2f, 1.6f, -0.3f), hmdRotation);

            // 初期フレームの姿勢追従とCanvasの描画が済んでからクリックする。
            eyes.rotation = Quaternion.Euler(25, 60, -30);
            yield return new WaitForSeconds(0.1f);
            AssertFirstPersonPose(camera, eyes, hmdRotation);
            ClickButton(viewpointButton, camera);
            var initialPosition = camera.transform.position;
            var initialRotation = camera.transform.rotation;
            // 頭の位置を保ったまま大きく回転させ、三人称の位置・向きが変わらないことを確かめる。
            eyes.parent.rotation = Quaternion.Euler(45, 170, 25) * eyes.parent.rotation;
            yield return null;
            Assert.That(Vector3.Distance(camera.transform.position, initialPosition), Is.LessThan(0.001f));
            Assert.That(Quaternion.Angle(camera.transform.rotation, initialRotation), Is.LessThan(0.1f));
            ClickButton(viewpointButton, camera);
            Assert.That(label.text, Is.EqualTo("Mirror  (B)"));
            ClickButton(viewpointButton, camera);

            ClickButton(playButton, camera);
            yield return null;
            ClickButton(viewpointButton, camera);
            Assert.That(playback.IsPlaying, Is.True);
            Assert.That(label.text, Is.EqualTo("Third Person  (B)"));
            AssertThirdPersonPose(camera, eyes, playback.transform.forward, hmdRotation);

            var cameraPosition = camera.transform.position;
            hmdRotation = Quaternion.Euler(2, -3, 1);
            camera.transform.SetLocalPositionAndRotation(new Vector3(-0.1f, 1.7f, 0.25f), hmdRotation);
            yield return new WaitForSeconds(0.3f);
            Assert.That(Vector3.Distance(camera.transform.position, cameraPosition), Is.GreaterThan(0.001f));
            AssertThirdPersonPose(camera, eyes, playback.transform.forward, hmdRotation);

            var eyesBeforeSwitch = eyes.position;
            ClickButton(viewpointButton, camera);
            Assert.That(playback.IsPlaying, Is.True);
            Assert.That(label.text, Is.EqualTo("Mirror  (B)"));
            ClickButton(viewpointButton, camera);
            Assert.That(label.text, Is.EqualTo("First Person  (B)"));
            Assert.That(eyes.position, Is.EqualTo(eyesBeforeSwitch));
            AssertFirstPersonPose(camera, eyes, hmdRotation);
        }

        /// <summary>アバターを停止した状態で、HMDの並進が三人称とミラーのカメラ位置に伝わらないことを確認する。</summary>
        [UnityTest]
        public IEnumerator ThirdPersonAndMirrorIgnoreHeadTranslation()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            var playback = Object.FindAnyObjectByType<DancePlayback>();
            var camera = Camera.main;
            var viewpointLabel = GameObject.Find("Switch Viewpoint").GetComponentInChildren<Text>();
            camera.GetComponent<TrackedPoseDriver>().enabled = false;
            var initialHeadPosition = new Vector3(0.2f, 1.6f, -0.3f);
            var movedHeadPosition = new Vector3(-0.4f, 1.2f, 0.5f);

            // XR Originがシーンの初期床オフセットを更新してから比較を始める。
            yield return new WaitForSeconds(0.1f);
            camera.transform.localRotation = Quaternion.Euler(16, -27, 19);

            // 一人称から順に切り替え、各視点で同じ前後・左右・上下の移動を再現する。
            foreach (var viewpoint in new[] { "Third Person  (B)", "Mirror  (B)" })
            {
                camera.transform.localPosition = initialHeadPosition;
                playback.ToggleViewpoint();
                Assert.That(viewpointLabel.text, Is.EqualTo(viewpoint));
                var initialCameraPosition = camera.transform.position;

                camera.transform.localPosition = movedHeadPosition;
                yield return null;

                Assert.That(Vector3.Distance(camera.transform.position, initialCameraPosition),
                    Is.LessThan(0.001f), viewpoint);
            }
        }

        /// <summary>HMDで見回してもステージのワールド姿勢と視点の位置が変わらず、撮影方向だけが変わることを確認する。</summary>
        [UnityTest]
        public IEnumerator ThirdPersonHeadRotationChangesOnlyViewDirection()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            var playback = Object.FindAnyObjectByType<DancePlayback>();
            var camera = Camera.main;
            var studio = GameObject.Find("Dance Studio").transform;
            var floor = studio.Find("Floor");
            var xrOrigin = GameObject.Find("XR Origin (VR)").transform;
            camera.GetComponent<TrackedPoseDriver>().enabled = false;
            camera.transform.SetLocalPositionAndRotation(new Vector3(0.2f, 1.6f, -0.3f), Quaternion.identity);
            playback.ToggleViewpoint();
            yield return new WaitForSeconds(0.1f);

            var studioPose = new Pose(studio.position, studio.rotation);
            var floorPose = new Pose(floor.position, floor.rotation);
            var originPose = new Pose(xrOrigin.position, xrOrigin.rotation);
            var cameraPose = new Pose(camera.transform.position, camera.transform.rotation);
            // HMDが正面を向いているときの視線と上方向を、床の法線と比較する。
            Assert.That(Vector3.Dot(camera.transform.forward, floor.up), Is.EqualTo(0f).Within(0.001f));
            Assert.That(Vector3.Dot(camera.transform.up, floor.up), Is.EqualTo(1f).Within(0.001f));
            // ヨー・ピッチ・ロールを含む大きな首振りを左右に入力し、基準方向からの回転を比較する。
            foreach (var hmdRotation in new[] { Quaternion.Euler(25, 60, -15), Quaternion.Euler(-20, -55, 12) })
            {
                camera.transform.localRotation = hmdRotation;
                yield return null;
                Assert.That(studio.position, Is.EqualTo(studioPose.position));
                Assert.That(studio.rotation, Is.EqualTo(studioPose.rotation));
                Assert.That(floor.position, Is.EqualTo(floorPose.position));
                Assert.That(floor.rotation, Is.EqualTo(floorPose.rotation));
                Assert.That(Vector3.Distance(xrOrigin.position, originPose.position), Is.LessThan(0.001f));
                Assert.That(Quaternion.Angle(xrOrigin.rotation, originPose.rotation), Is.LessThan(0.1f));
                Assert.That(Vector3.Distance(camera.transform.position, cameraPose.position), Is.LessThan(0.001f));
                Assert.That(Quaternion.Angle(camera.transform.rotation, cameraPose.rotation * hmdRotation), Is.LessThan(0.1f));
            }
        }

        /// <summary>三人称視点でHMDを下に向ければ、収録全体でアバターの足先まで見えることを確認する。</summary>
        [UnityTest]
        public IEnumerator ThirdPersonKeepsAvatarInFrameWhenLookingDown()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            var playback = Object.FindAnyObjectByType<DancePlayback>();
            var camera = Camera.main;
            camera.GetComponent<TrackedPoseDriver>().enabled = false;
            // HMDを正面から20度下に向けたときの追跡姿勢を再現する。
            camera.transform.localRotation = Quaternion.Euler(20, 0, 0);
            var renderers = playback.transform.GetChild(0).GetComponentsInChildren<MeshRenderer>();
            playback.ToggleViewpoint();
            playback.PlayFromStart();

            var deadline = Time.realtimeSinceStartup + 25;
            var originalTimeScale = Time.timeScale;
            try
            {
                Time.timeScale = 5;
                // 収録の各フレームで、下を向いたときのアバターの描画範囲を確認する。
                while (playback.IsPlaying && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                    AssertAvatarInFrame(camera, renderers);
                }
            }
            finally
            {
                Time.timeScale = originalTimeScale;
            }

            Assert.That(playback.IsPlaying, Is.False);
        }

        /// <summary>鏡枠がスタジオ中央で左右の壁と床・天井の内面まで届くことを確認する。</summary>
        [UnityTest]
        public IEnumerator MirrorMarkerUsesStudioCenterAndRoomHeight()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            var studio = GameObject.Find("Dance Studio").transform;
            var floor = studio.Find("Floor").GetComponent<BoxCollider>().bounds;
            var leftWall = studio.Find("Walls/Left Wall").GetComponent<BoxCollider>().bounds;
            var rightWall = studio.Find("Walls/Right Wall").GetComponent<BoxCollider>().bounds;
            var playback = Object.FindAnyObjectByType<DancePlayback>();
            var plane = playback.transform.Find("Mirror Plane");
            var bottom = plane.Find("Floor Marker").GetComponent<MeshRenderer>().bounds;
            var top = plane.Find("Top Marker").GetComponent<MeshRenderer>().bounds;
            var center = new Vector3(floor.center.x, floor.max.y, floor.center.z);
            Assert.That(Vector3.Distance(plane.position, center), Is.LessThan(0.001f));
            Assert.That(bottom.min.x, Is.EqualTo(leftWall.max.x).Within(0.001f));
            Assert.That(bottom.max.x, Is.EqualTo(rightWall.min.x).Within(0.001f));
            Assert.That(bottom.min.y, Is.EqualTo(floor.max.y).Within(0.001f));
            var ceiling = studio.Find("Ceiling").GetComponent<BoxCollider>().bounds;
            Assert.That(top.max.y, Is.EqualTo(ceiling.min.y).Within(0.001f));
            // 左右の縦枠も床から天井まで途切れず伸びているかを順に確認する。
            foreach (var markerName in new[] { "Left Marker", "Right Marker" })
            {
                var side = plane.Find(markerName).GetComponent<MeshRenderer>().bounds;
                Assert.That(side.min.y, Is.EqualTo(floor.max.y).Within(0.001f), markerName);
                Assert.That(side.max.y, Is.EqualTo(ceiling.min.y).Within(0.001f), markerName);
            }
            Assert.That(plane.Find("Wall Above Mirror"), Is.Null);
        }

        /// <summary>鏡像の移動と骨の向き、頭の位置とHMD姿勢から決まる鏡視点を確認する。</summary>
        [UnityTest]
        public IEnumerator MirrorReflectsRecordingAndFollowsHeadWithoutItsRotation()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            var playback = Object.FindAnyObjectByType<DancePlayback>();
            var source = playback.transform.GetChild(0);
            var plane = playback.transform.Find("Mirror Plane");
            var reflected = plane.Find("Reflection Space/Reflected Playback Space/Reflected Avatar");
            Assert.That(plane.Find("Floor Marker").GetComponent<MeshRenderer>().enabled, Is.True);
            var sourceBones = source.GetComponentsInChildren<Transform>();
            var reflectedBones = reflected.GetComponentsInChildren<Transform>();
            var head = sourceBones.Single(bone => bone.name == "Eyes").parent;
            // head の子にある頭部モデルが、本体と鏡像で同じメッシュを参照することを確認する。
            var headModel = head.Find("Head Model");
            var reflectedHeadModel = reflectedBones.Single(bone => bone.name == "Eyes").parent.Find("Head Model");
            Assert.That(headModel, Is.Not.Null);
            Assert.That(reflectedHeadModel, Is.Not.Null);
            var headMesh = headModel.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(headMesh, Is.Not.Null);
            Assert.That(headMesh.name, Is.EqualTo("MocopiHead"));
            Assert.That(headMesh.bounds.size.y, Is.EqualTo(0.173f).Within(0.001f));
            Assert.That(reflectedHeadModel.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(headMesh));
            var headRenderer = headModel.GetComponent<MeshRenderer>();
            var reflectedHeadRenderer = reflectedHeadModel.GetComponent<MeshRenderer>();
            Assert.That(headRenderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.ShadowsOnly));
            var depth = plane.InverseTransformPoint(head.position).z;
            Assert.That(depth, Is.LessThan(0));

            var camera = Camera.main;
            camera.GetComponent<TrackedPoseDriver>().enabled = false;
            var hmdRotation = Quaternion.Euler(16, -27, 19);
            camera.transform.SetLocalPositionAndRotation(new Vector3(0.2f, 1.6f, 0.3f), hmdRotation);
            // XR Originが初期化時の床オフセットを書き終えてから視点を切り替える。
            yield return new WaitForSeconds(0.1f);
            playback.ToggleViewpoint();
            Assert.That(headRenderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));
            Assert.That(headRenderer.forceRenderingOff, Is.False);
            playback.ToggleViewpoint();
            Assert.That(headRenderer.forceRenderingOff, Is.True);
            Assert.That(reflectedHeadRenderer.enabled && !reflectedHeadRenderer.forceRenderingOff, Is.True);
            Assert.That(reflectedHeadRenderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));
            playback.PlayFromStart();
            var start = head.position;
            var maxHeadDepth = float.NegativeInfinity;
            var moved = false;
            var deadline = Time.realtimeSinceStartup + 25f;
            var originalTimeScale = Time.timeScale;
            try
            {
                Time.timeScale = 5;
                // 全収録にわたり、各ボーンの位置と向きが鏡面に対して対称であることを確認する。
                while (playback.IsPlaying && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                    for (var index = 0; index < sourceBones.Length; index++)
                    {
                        var bone = sourceBones[index];
                        var mirrorBone = reflectedBones[index];
                        var point = plane.InverseTransformPoint(bone.position);
                        point.z = -point.z;
                        Assert.That(Vector3.Distance(plane.TransformPoint(point), mirrorBone.position),
                            Is.LessThan(0.001f), bone.name);
                        var axis = plane.InverseTransformDirection(bone.localToWorldMatrix.MultiplyVector(Vector3.forward));
                        axis.z = -axis.z;
                        var mirrorAxis = mirrorBone.localToWorldMatrix.MultiplyVector(Vector3.forward);
                        Assert.That(Vector3.Distance(plane.TransformDirection(axis), mirrorAxis), Is.LessThan(0.001f),
                            bone.name);
                    }

                    var headInPlane = plane.InverseTransformPoint(head.position);
                    maxHeadDepth = Mathf.Max(maxHeadDepth, headInPlane.z);
                    moved |= Vector3.Distance(start, head.position) > 0.01f;
                    headInPlane.z = depth;
                    var target = plane.TransformPoint(headInPlane);
                    Assert.That(Vector3.Distance(camera.transform.position, target), Is.LessThan(0.001f),
                        $"Camera: {camera.transform.position:F4}, target: {target:F4}, frame: {Time.frameCount}");
                    Assert.That(Quaternion.Angle(camera.transform.rotation, plane.rotation * hmdRotation),
                        Is.LessThan(0.1f));
                }
            }
            finally
            {
                Time.timeScale = originalTimeScale;
            }

            Assert.That(playback.IsPlaying, Is.False);
            Assert.That(moved, Is.True);
            Assert.That(maxHeadDepth, Is.LessThan(0f), "The recording should stay in front of the mirror.");
            var cameraPosition = camera.transform.position;
            head.rotation = Quaternion.Euler(45, 100, -32);
            yield return null;
            Assert.That(Vector3.Distance(camera.transform.position, cameraPosition), Is.LessThan(0.001f));
            head.position += plane.right * 0.3f + plane.up * 0.2f + plane.forward * 0.4f;
            yield return null;
            var expected = cameraPosition + plane.right * 0.3f + plane.up * 0.2f;
            Assert.That(Vector3.Distance(camera.transform.position, expected), Is.LessThan(0.001f));
        }

        /// <summary>Gameビュー上でボタンにヒットすることを確かめ、クリックを送る。</summary>
        private static void ClickButton(Button button, Camera camera)
        {
            var pointer = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(camera, button.transform.position)
            };
            var hits = new System.Collections.Generic.List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer, hits);
            Assert.That(hits.FirstOrDefault().gameObject, Is.EqualTo(button.gameObject));
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
        }

        /// <summary>三人称の固定オフセットと、床と平行な基準方向に重ねたHMD回転を確認する。</summary>
        private static void AssertThirdPersonPose(Camera camera, Transform eyes, Vector3 heading, Quaternion hmdRotation)
        {
            var target = eyes.parent.position - heading * 2.8f + Vector3.up * 0.25f;
            var framingRotation = Quaternion.LookRotation(heading, Vector3.up);
            Assert.That(Vector3.Distance(camera.transform.position, target), Is.LessThan(0.001f));
            Assert.That(Quaternion.Angle(camera.transform.rotation, framingRotation * hmdRotation), Is.LessThan(0.1f));
        }

        /// <summary>各メッシュを囲むボックスの8頂点を画面座標に変換して、表示範囲を確認する。</summary>
        private static void AssertAvatarInFrame(Camera camera, MeshRenderer[] renderers)
        {
            foreach (var renderer in renderers)
            {
                var bounds = renderer.bounds;
                for (var corner = 0; corner < 8; corner++)
                {
                    var point = new Vector3((corner & 1) == 0 ? bounds.min.x : bounds.max.x,
                        (corner & 2) == 0 ? bounds.min.y : bounds.max.y,
                        (corner & 4) == 0 ? bounds.min.z : bounds.max.z);
                    var viewport = camera.WorldToViewportPoint(point);
                    if (viewport.z < camera.nearClipPlane || viewport.x < 0 || viewport.x > 1 ||
                        viewport.y < 0 || viewport.y > 1)
                    {
                        Assert.Fail($"{renderer.name} is outside the viewport at frame {Time.frameCount}: {viewport}.");
                    }
                }
            }
        }

        /// <summary>目の位置に固定し、ピッチ・ロールを含む目の回転にHMDの回転を重ねることを確認する。</summary>
        private static void AssertFirstPersonPose(Camera camera, Transform eyes, Quaternion hmdRotation)
        {
            AssertCameraAtEyes(camera, eyes);
            var targetRotation = eyes.rotation * hmdRotation;
            Assert.That(Quaternion.Angle(camera.transform.rotation, targetRotation), Is.LessThan(0.1f));
        }

        /// <summary>目とカメラの中心が1mm以内にあるかを確認する。</summary>
        private static void AssertCameraAtEyes(Camera camera, Transform eyes)
        {
            Assert.That(Vector3.Distance(camera.transform.position, eyes.position), Is.LessThan(0.001f));
        }
    }
}
