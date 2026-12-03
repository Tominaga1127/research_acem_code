using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DanceLearning.Tests
{
    /// <summary>Mainの速度・停止・シーク・区間指定を、実際の再生コンポーネントとCanvasで確認する。</summary>
    public sealed class DancePlaybackControlsTests
    {
        /// <summary>スティックは中央に戻るまで、押し続けたり逆に倒したりしても連続入力しない。</summary>
        [Test]
        public void StickRequiresReturnToCentreBetweenSteps()
        {
            var latched = false;
            Assert.That(PlaybackControllerInput.ReadSpeedStep(-0.3f, ref latched), Is.Zero);
            Assert.That(PlaybackControllerInput.ReadSpeedStep(-0.8f, ref latched), Is.EqualTo(-1));
            Assert.That(PlaybackControllerInput.ReadSpeedStep(-1f, ref latched), Is.Zero);
            Assert.That(PlaybackControllerInput.ReadSpeedStep(0.8f, ref latched), Is.Zero);
            Assert.That(PlaybackControllerInput.ReadSpeedStep(0.2f, ref latched), Is.Zero);
            Assert.That(PlaybackControllerInput.ReadSpeedStep(0.8f, ref latched), Is.EqualTo(1));
        }

        /// <summary>速度の6段階と音のピッチ、停止中・再生中の操作の切り替えを確認する。</summary>
        [UnityTest]
        public IEnumerator SpeedAndOverlayFollowPlaybackState()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            var playback = Object.FindAnyObjectByType<DancePlayback>();
            var audio = playback.GetComponent<AudioSource>();
            var canvas = GameObject.Find("Playback UI").transform;
            var play = canvas.Find("Play Recording").GetComponent<Button>();
            var label = play.GetComponentInChildren<Text>();
            var bar = canvas.Find("Seek Bar");
            var speed = bar.Find("Playback Speed");
            var clear = bar.Find("Clear Range").gameObject;
            var floor = canvas.Find("Switch Floor").gameObject;
            var viewpoint = canvas.Find("Switch Viewpoint").gameObject;
            var slower = speed.Find("Slower").GetComponent<Button>();
            var faster = speed.Find("Faster").GetComponent<Button>();
            Assert.That(faster.interactable, Is.False);
            Assert.That(playback.Speed, Is.EqualTo(1f));

            // 画面のボタンから全段階をたどり、上下限のボタンが無効になることを確認する。
            for (var step = 9; step >= 5; step--)
            {
                slower.onClick.Invoke();
                Assert.That(playback.Speed, Is.EqualTo(step / 10f));
                Assert.That(audio.pitch, Is.EqualTo(playback.Speed).Within(0.001f));
            }
            Assert.That(slower.interactable, Is.False);
            playback.ChangeSpeed(-1);
            Assert.That(playback.Speed, Is.EqualTo(0.5f));
            faster.onClick.Invoke();
            Assert.That(playback.Speed, Is.EqualTo(0.6f));

            play.onClick.Invoke();
            Assert.That(label.text, Is.EqualTo("Stop  (A)"));
            Assert.That(bar.gameObject.activeInHierarchy, Is.True);
            Assert.That(speed.gameObject.activeInHierarchy, Is.False);
            Assert.That(clear.activeSelf, Is.False);
            Assert.That(floor.activeSelf, Is.False);
            Assert.That(viewpoint.activeSelf, Is.False);
            playback.ChangeSpeed(-1);
            Assert.That(audio.pitch, Is.EqualTo(0.5f).Within(0.001f));

            // 2フレームの間で0.5倍分だけ時刻が進み、Stopでその時刻と姿勢を保持する。
            var oldCapture = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 0.1f;
                yield return null;
                var position = playback.Position;
                yield return null;
                Assert.That(playback.Position - position, Is.EqualTo(0.05f).Within(0.002f));
                position = playback.Position;
                var eyes = Camera.main.transform.position;
                play.onClick.Invoke();
                yield return null;
                Assert.That(playback.Position, Is.EqualTo(position));
                Assert.That(Vector3.Distance(Camera.main.transform.position, eyes), Is.LessThan(0.001f));
                Assert.That(audio.isPlaying, Is.False);
                Assert.That(label.text, Is.EqualTo("Play  (A)"));
                Assert.That(speed.gameObject.activeInHierarchy, Is.True);
                Assert.That(clear.activeSelf, Is.True);
                Assert.That(floor.activeSelf, Is.True);
                Assert.That(viewpoint.activeSelf, Is.True);

                play.onClick.Invoke();
                Assert.That(playback.Position, Is.Zero);
            }
            finally
            {
                Time.captureDeltaTime = oldCapture;
            }
        }

        /// <summary>マウスによるシークと、コントローラー照準から区間端点を求める処理を確認する。</summary>
        [UnityTest]
        public IEnumerator TimelineSupportsSeekingAndEditingARange()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            var playback = Object.FindAnyObjectByType<DancePlayback>();
            var bar = GameObject.Find("Seek Bar").GetComponent<PlaybackControls>();
            var track = (RectTransform)bar.transform.Find("Track");
            var camera = Camera.main;
            var duration = playback.Duration;
            var audio = playback.GetComponent<AudioSource>();
            var savedClip = audio.clip;
            var music = AudioClip.Create("Seek Test Music", Mathf.CeilToInt(duration + 1f) * 8000, 1, 8000, false);

            try
            {
                audio.clip = music;
                // 初回描画でRaycasterがバーの描画順を取得してからマウス入力を送る。
                yield return null;
                Canvas.ForceUpdateCanvases();
                var pointer = new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                    position = RectTransformUtility.WorldToScreenPoint(camera, TrackPoint(track, 0.2f))
                };
                var hits = new System.Collections.Generic.List<RaycastResult>();
                EventSystem.current.RaycastAll(pointer, hits);
                Assert.That(hits, Is.Not.Empty);
                Assert.That(hits[0].gameObject, Is.SameAs(bar.gameObject));
                pointer.pointerPressRaycast = hits[0];
                ExecuteEvents.Execute(bar.gameObject, pointer, ExecuteEvents.pointerDownHandler);
                pointer.position = RectTransformUtility.WorldToScreenPoint(camera, TrackPoint(track, 0.3f));
                ExecuteEvents.Execute(bar.gameObject, pointer, ExecuteEvents.dragHandler);
                ExecuteEvents.Execute(bar.gameObject, pointer, ExecuteEvents.pointerUpHandler);
                Assert.That(playback.Position, Is.EqualTo(duration * 0.3f).Within(0.01f));
                Assert.That(audio.isPlaying, Is.False);

                playback.PlayFromStart();
                Assert.That(playback.BeginSeek(0.65f), Is.True);
                Assert.That(audio.isPlaying, Is.False);
                var scrubPosition = playback.Position;
                yield return null;
                Assert.That(playback.Position, Is.EqualTo(scrubPosition));
                playback.EndSeek();
                Assert.That(audio.isPlaying, Is.True);
                Assert.That(audio.timeSamples / (float)music.frequency, Is.EqualTo(scrubPosition).Within(0.08f));

                MarkAimedPoint(bar, track, playback, 0.4f);
                MarkAimedPoint(bar, track, playback, 0.4f + 0.05f / duration);
                Assert.That(playback.PlaybackRange, Is.Null);
                Assert.That(track.Find("Pending Endpoint").gameObject.activeSelf, Is.True);
                MarkAimedPoint(bar, track, playback, 0.1f);
                Assert.That(playback.PlaybackRange.Value.x, Is.EqualTo(duration * 0.1f).Within(0.001f));
                Assert.That(playback.Position, Is.EqualTo(playback.PlaybackRange.Value.x));
                Assert.That(track.Find("Pending Endpoint").gameObject.activeSelf, Is.False);
                Assert.That(track.Find("Playback Range").gameObject.activeSelf, Is.True);

                // 確定済みの区間外にも新しい端点を置けるが、シークは区間の端で止まる。
                MarkAimedPoint(bar, track, playback, 3.25f / duration);
                MarkAimedPoint(bar, track, playback, 3f / duration);
                Assert.That(playback.PlaybackRange.Value.y, Is.EqualTo(3.25f).Within(0.001f));
                Assert.That(playback.BeginSeek(0f), Is.True);
                Assert.That(playback.Position, Is.EqualTo(playback.PlaybackRange.Value.x));
                playback.EndSeek();

                var deadline = Time.realtimeSinceStartup + 3f;
                while (playback.IsPlaying && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.That(playback.IsPlaying, Is.False);
                Assert.That(playback.Position, Is.EqualTo(playback.PlaybackRange.Value.y));
                Assert.That(audio.isPlaying, Is.False);

                playback.PlayFromStart();
                Assert.That(playback.Position, Is.EqualTo(playback.PlaybackRange.Value.x));
                playback.TogglePlayback();
                bar.transform.Find("Clear Range").GetComponent<Button>().onClick.Invoke();
                Assert.That(playback.PlaybackRange, Is.Null);
                Assert.That(track.Find("Playback Range").gameObject.activeSelf, Is.False);
                playback.PlayFromStart();
                Assert.That(playback.Position, Is.Zero);
            }
            finally
            {
                if (playback.IsPlaying)
                    playback.TogglePlayback();
                audio.clip = savedClip;
                Object.Destroy(music);
            }
        }

        /// <summary>照準線と先端が操作パネル・シーンの面・空間に対応し、追跡が途切れると隠れることを確認する。</summary>
        [UnityTest]
        public IEnumerator ControllerAimShowsBeamAndTipAtTheTarget()
        {
            yield return SceneManager.LoadSceneAsync("Assets/DanceLearning/Scenes/Main.unity");
            var controls = GameObject.Find("Seek Bar").GetComponent<PlaybackControls>();
            var track = (RectTransform)controls.transform.Find("Track");
            var parent = new GameObject("Test Controller Aim");
            using var visual = new ControllerAimVisual(parent.transform);
            var beam = parent.GetComponentInChildren<LineRenderer>(true);
            var tip = beam.transform.Find("Aim Tip").GetComponent<LineRenderer>();
            var surface = new GameObject("Test Aim Surface", typeof(BoxCollider));
            try
            {
                var target = TrackPoint(track, 0.4f);
                var ray = new Ray(target - track.forward * 0.5f, track.forward);
                visual.Show(ray, controls, track.right);
                Assert.That(beam.gameObject.activeInHierarchy, Is.True);
                Assert.That(tip.gameObject.activeInHierarchy, Is.True);
                Assert.That(beam.sharedMaterial.shader.name, Is.EqualTo("Sprites/Default"));
                Assert.That(Vector3.Distance(beam.GetPosition(0), ray.origin), Is.LessThan(0.001f));
                Assert.That(Vector3.Distance(beam.GetPosition(1), target), Is.LessThan(0.01f));
                Assert.That(Vector3.Distance((tip.GetPosition(0) + tip.GetPosition(1)) / 2f, target),
                    Is.LessThan(0.01f));
                var hoverColor = beam.startColor;

                // スタジオの外側で別の面を指し、その面を外した場合は最大距離まで線が伸びる。
                ray = new Ray(Vector3.up * 30f, Vector3.forward);
                surface.transform.position = ray.GetPoint(2f);
                Physics.SyncTransforms();
                visual.Show(ray, controls, Vector3.right);
                Assert.That(beam.startColor, Is.Not.EqualTo(hoverColor));
                Assert.That(beam.GetPosition(1).z, Is.EqualTo(1.5f).Within(0.01f));
                surface.SetActive(false);
                visual.Show(ray, controls, Vector3.right);
                Assert.That(beam.GetPosition(1).z, Is.EqualTo(ControllerAimVisual.MaximumDistance).Within(0.01f));

                visual.Hide();
                Assert.That(beam.gameObject.activeInHierarchy, Is.False);
                Assert.That(tip.gameObject.activeInHierarchy, Is.False);
            }
            finally
            {
                Object.Destroy(surface);
                Object.Destroy(parent);
            }
        }

        /// <summary>バーに向くレイを作り、取得した位置で端点を指定する。</summary>
        private static void MarkAimedPoint(PlaybackControls bar, RectTransform track, DancePlayback playback,
            float fraction)
        {
            var point = TrackPoint(track, fraction);
            var ray = new Ray(point - track.forward * 0.5f, track.forward);
            Assert.That(bar.TryGetAim(ray, false, out var aimed, out var hovering), Is.True);
            Assert.That(hovering, Is.True);
            playback.MarkRangePoint(aimed);
        }

        /// <summary>バーの割合をワールド座標に変換する。</summary>
        private static Vector3 TrackPoint(RectTransform track, float fraction)
        {
            return track.TransformPoint(new Vector3(Mathf.Lerp(track.rect.xMin, track.rect.xMax, fraction), 0f));
        }
    }
}
