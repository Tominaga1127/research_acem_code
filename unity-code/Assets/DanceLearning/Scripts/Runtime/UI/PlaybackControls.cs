using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DanceLearning
{
    /// <summary>Mainのワールド空間Canvasにシークバーと設定を配置し、マウスとXRの照準を受け取る。</summary>
    internal sealed class PlaybackControls : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        private static readonly Color PanelColor = new(0.07f, 0.18f, 0.23f);
        private static readonly Color RangeColor = new(0.22f, 0.56f, 0.67f);
        private static readonly Color MarkerColor = new(1f, 0.73f, 0.32f);

        private DancePlayback playback;
        private RectTransform bar;
        private RectTransform track;
        private RectTransform selection;
        private RectTransform pending;
        private RectTransform playhead;
        private RectTransform aim;
        private Button playButton;
        private Button viewpointButton;
        private Button floorButton;
        private Button slowerButton;
        private Button fasterButton;
        private Button clearButton;
        private Button[] rayButtons;
        private Text playLabel;
        private Text speedLabel;
        private GameObject speedPanel;
        private int? pointerId;

        /// <summary>保存済みのボタンを再利用し、タイムラインと停止中の設定を実行時に追加する。</summary>
        internal static PlaybackControls Create(DancePlayback playback, Button play, Button viewpoint, Button floor)
        {
            var rect = CreateRect("Seek Bar", play.transform.parent, new Vector2(0f, -116f), new Vector2(532f, 70f));
            AddImage(rect, PanelColor, true);
            var controls = rect.gameObject.AddComponent<PlaybackControls>();
            controls.playback = playback;
            controls.bar = rect;
            controls.playButton = play;
            controls.viewpointButton = viewpoint;
            controls.floorButton = floor;
            controls.playLabel = play.GetComponentInChildren<Text>(true);

            // つまみの半幅を確保し、始点と終点でもバーの枠からはみ出さないようにする。
            controls.track = CreateRect("Track", rect, Vector2.zero, new Vector2(500f, 12f));
            AddImage(controls.track, new Color(0.28f, 0.38f, 0.42f));
            controls.selection = CreateMarker("Playback Range", controls.track, RangeColor, 0f, 12f);
            controls.pending = CreateMarker("Pending Endpoint", controls.track, MarkerColor, 6f, 42f);
            controls.playhead = CreateMarker("Playhead", controls.track, Color.white, 12f, 34f);
            controls.aim = CreateMarker("Controller Aim", controls.track, new Color(0.51f, 0.90f, 1f), 4f, 50f);
            controls.aim.gameObject.SetActive(false);

            var speed = CreateRect("Playback Speed", rect, new Vector2(-146f, 78f), new Vector2(240f, 62f));
            AddImage(speed, PanelColor);
            controls.speedPanel = speed.gameObject;
            controls.speedLabel = CreateLabel(speed, "Speed Label", "", Vector2.zero, new Vector2(110f, 62f));
            controls.slowerButton = CreateButton(speed, "Slower", "−", new Vector2(-89f, 0f), 62f,
                () => playback.ChangeSpeed(-1));
            controls.fasterButton = CreateButton(speed, "Faster", "+", new Vector2(89f, 0f), 62f,
                () => playback.ChangeSpeed(1));
            controls.clearButton = CreateButton(rect, "Clear Range", "Clear Range", new Vector2(-143f, -69f), 246f,
                playback.ClearRange);
            controls.rayButtons = new[] { play, viewpoint, floor, controls.slowerButton, controls.fasterButton,
                controls.clearButton };
            return controls;
        }

        /// <summary>再生中は設定を隠し、同じボタンの表示をPlayとStopで切り替える。</summary>
        internal void SetPlaybackState()
        {
            var stopped = !playback.IsPlaying;
            gameObject.SetActive(playback.isActiveAndEnabled);
            playButton.interactable = playback.Duration > 0f && playback.isActiveAndEnabled;
            playLabel.text = stopped ? "Play  (A)" : "Stop  (A)";
            viewpointButton.gameObject.SetActive(stopped);
            floorButton.gameObject.SetActive(stopped);
            speedPanel.SetActive(stopped);
            clearButton.gameObject.SetActive(stopped);
            UpdateRangeControl();
            UpdateSpeed();
            UpdateTimeline();
        }

        /// <summary>再生コンポーネントの無効化時にドラッグと照準を解除する。</summary>
        internal void DisableInput()
        {
            pointerId = null;
            if (aim != null)
                aim.gameObject.SetActive(false);
            if (playButton != null)
                playButton.interactable = false;
            gameObject.SetActive(false);
        }

        /// <summary>現在の速度と、上下限に対応するボタンの押せる状態を更新する。</summary>
        internal void UpdateSpeed()
        {
            speedLabel.text = playback.Speed.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "x";
            slowerButton.interactable = playback.Speed > 0.5f;
            fasterButton.interactable = playback.Speed < 1f;
        }

        /// <summary>確定区間か指定途中の端点があるときに、区間解除を有効にする。</summary>
        internal void UpdateRangeControl()
        {
            clearButton.interactable = playback.PlaybackRange.HasValue || playback.PendingRangePoint.HasValue;
        }

        /// <summary>全収録を基準に、再生位置、確定区間、指定中の端点を時間軸に配置する。</summary>
        internal void UpdateTimeline()
        {
            var duration = playback.Duration;
            if (duration <= 0f)
                return;

            SetMarker(playhead, playback.Position / duration);
            var range = playback.PlaybackRange;
            selection.gameObject.SetActive(range.HasValue);
            if (range.HasValue)
            {
                var bounds = range.Value;
                SetMarker(selection, (bounds.x + bounds.y) * 0.5f / duration);
                selection.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                    (bounds.y - bounds.x) / duration * track.rect.width);
            }

            var endpoint = playback.PendingRangePoint;
            pending.gameObject.SetActive(endpoint.HasValue);
            if (endpoint.HasValue)
                SetMarker(pending, endpoint.Value / duration);
        }

        /// <summary>コントローラーのレイをバーの平面に投影する。ドラッグ中は横方向を両端で丸める。</summary>
        internal bool TryGetAim(Ray ray, bool dragging, out float fraction, out bool hovering)
        {
            fraction = 0f;
            hovering = false;
            if (!TryHitPlane(ray, bar, out var point))
                return false;
            hovering = bar.rect.Contains(bar.InverseTransformPoint(point));
            fraction = TrackFraction(point);
            return hovering || dragging;
        }

        /// <summary>シークバーを指しているときだけ、コントローラーの照準位置を示す。</summary>
        internal void ShowAim(bool visible, float fraction)
        {
            aim.gameObject.SetActive(visible);
            if (visible)
                SetMarker(aim, fraction);
        }

        /// <summary>照準レイがシークバーか有効なボタンを指すとき、表示用にその交点を返す。</summary>
        internal bool TryGetPanelHit(Ray ray, out Vector3 point)
        {
            return TryHitPlane(ray, bar, out point) &&
                (bar.rect.Contains(bar.InverseTransformPoint(point)) || GetAimedButton(point) != null);
        }

        /// <summary>トリガーで指した有効なボタンに、マウスと同じクリックを送る。</summary>
        internal void ClickAimedButton(Ray ray)
        {
            if (TryHitPlane(ray, bar, out var point))
                GetAimedButton(point)?.onClick.Invoke();
        }

        /// <summary>平面上の交点が重なる操作を探し、非表示や無効のボタンは候補から外す。</summary>
        private Button GetAimedButton(Vector3 point)
        {
            foreach (var button in rayButtons)
            {
                var rect = (RectTransform)button.transform;
                if (button.isActiveAndEnabled && button.IsInteractable() &&
                    rect.rect.Contains(rect.InverseTransformPoint(point)))
                    return button;
            }

            return null;
        }

        /// <summary>Gameビューの左クリックでドラッグを開始する。</summary>
        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && pointerId == null &&
                TryGetPointerFraction(eventData, out var fraction) && playback.BeginSeek(fraction))
                pointerId = eventData.pointerId;
        }

        /// <summary>ドラッグを始めたポインターだけが再生位置を更新する。</summary>
        public void OnDrag(PointerEventData eventData)
        {
            if (pointerId == eventData.pointerId && TryGetPointerFraction(eventData, out var fraction))
                playback.SeekTo(fraction);
        }

        /// <summary>マウスを離したらシーク操作を終了する。</summary>
        public void OnPointerUp(PointerEventData eventData)
        {
            if (pointerId != eventData.pointerId)
                return;
            pointerId = null;
            playback.EndSeek();
        }

        /// <summary>マウスの画面座標とXRのワールド座標を同じ時間軸で扱う。</summary>
        private bool TryGetPointerFraction(PointerEventData eventData, out float fraction)
        {
            var hit = RectTransformUtility.ScreenPointToWorldPointInRectangle(
                bar, eventData.position, eventData.pressEventCamera, out var point);
            fraction = hit ? TrackFraction(point) : 0f;
            return hit;
        }

        private float TrackFraction(Vector3 point)
        {
            return Mathf.InverseLerp(track.rect.xMin, track.rect.xMax, track.InverseTransformPoint(point).x);
        }

        /// <summary>UIに向かう前面からのレイだけを操作として扱う。</summary>
        private static bool TryHitPlane(Ray ray, RectTransform rect, out Vector3 point)
        {
            var plane = new Plane(-rect.forward, rect.position);
            if (Vector3.Dot(ray.direction, plane.normal) < 0f && plane.Raycast(ray, out var distance))
            {
                point = ray.GetPoint(distance);
                return true;
            }
            point = default;
            return false;
        }

        private void SetMarker(RectTransform marker, float fraction)
        {
            marker.anchoredPosition = new Vector2(Mathf.Lerp(track.rect.xMin, track.rect.xMax, fraction), 0f);
        }

        private static RectTransform CreateMarker(string name, Transform parent, Color color, float width, float height)
        {
            var rect = CreateRect(name, parent, Vector2.zero, new Vector2(width, height));
            AddImage(rect, color);
            return rect;
        }

        private static Button CreateButton(RectTransform parent, string name, string caption, Vector2 position,
            float width, UnityEngine.Events.UnityAction action)
        {
            var size = new Vector2(width, 62f);
            var rect = CreateRect(name, parent, position, size);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = AddImage(rect, PanelColor, true);
            button.onClick.AddListener(action);
            CreateLabel(rect, "Label", caption, Vector2.zero, size);
            return button;
        }

        private static Text CreateLabel(Transform parent, string name, string caption, Vector2 position, Vector2 size)
        {
            var rect = CreateRect(name, parent, position, size);
            var label = rect.gameObject.AddComponent<Text>();
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.text = caption;
            label.fontSize = 30;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = Color.white;
            label.raycastTarget = false;
            return label;
        }

        private static Image AddImage(RectTransform rect, Color color, bool raycastTarget = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycastTarget;
            return image;
        }

        private static RectTransform CreateRect(string name, Transform parent, Vector2 position, Vector2 size)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }
    }
}
