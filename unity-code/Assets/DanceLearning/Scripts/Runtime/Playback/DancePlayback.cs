using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Serialization;
using UnityEngine.UI;
using UnityEngine.XR;
#if UNITY_EDITOR
using UnityEngine.Rendering.Universal;
#endif

[assembly: InternalsVisibleTo("DanceLearning.EditMode.Tests")]

namespace DanceLearning
{
    /// <summary>
    /// 各アバターの収録と鏡像を再生し、楽曲・カウント表示・XR視点・床面操作を管理する。
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed class DancePlayback : MonoBehaviour
    {
        private const float ThirdPersonAimBelowHead = 0.75f;
        public const string CheckerFloorLabel = "Checker  (X)";
        private const string OakFloorLabel = "Oak  (X)";
        private const int CountLength = 8;

        [SerializeField, Tooltip("Dance Playback 直下に配置した各アバターと、その収録クリップ")]
        private AvatarRecording[] recordings = System.Array.Empty<AvatarRecording>();
        [SerializeField, HideInInspector, FormerlySerializedAs("avatar")] private GameObject legacyAvatar;
        [SerializeField, HideInInspector, FormerlySerializedAs("clip")] private AnimationClip legacyClip;
        [SerializeField, Tooltip("視点が追従する基準アバターの Eyes")] private Transform eyes;
        [SerializeField] private Transform xrOrigin;
        [SerializeField] private Camera viewCamera;
        [SerializeField] private Button playButton;
        [SerializeField] private Button viewpointButton;
        [SerializeField] private Text viewpointLabel;
        [SerializeField] private Button floorButton;
        [SerializeField] private Text floorLabel;
        [SerializeField] private Material oakFloorMaterial;
        [SerializeField, Min(0)] private float thirdPersonDistance = 2.8f;
        [SerializeField, Min(0)] private float thirdPersonHeight = 0.25f;
        [SerializeField, Tooltip("鏡面の基準となる Dance Studio のルート")] private Transform studio;
        [SerializeField] private Material mirrorMarkerMaterial;
        [SerializeField, HideInInspector, Min(0f), Tooltip("一定テンポのBPM。0は未設定。")]
        private float bpm;
        [SerializeField, HideInInspector, Range(1, CountLength), Tooltip("曲の先頭に表示するカウント。")]
        private int startCount = 1;

        private enum Viewpoint { FirstPerson, ThirdPerson, Mirror }

        /// <summary>1体分の再生先とクリップ、および鏡像の表示状態を保持する。</summary>
        [System.Serializable]
        private sealed class AvatarRecording
        {
            [SerializeField] private GameObject avatar;
            [SerializeField] private AnimationClip clip;

            private GameObject reflectedAvatar;
            private Renderer[] renderers;
            private bool[] renderingWasOff;

            public bool IsConfigured => avatar != null && clip != null;
            public float Duration => clip.length;
#if UNITY_EDITOR
            public GameObject Avatar => avatar;
#endif

            public AvatarRecording(GameObject avatar, AnimationClip clip)
            {
                this.avatar = avatar;
                this.clip = clip;
            }

            /// <summary>指定時刻の姿勢を本体と鏡像に適用し、クリップ終了後は最後の姿勢を保つ。</summary>
            public void ApplyPose(float time)
            {
                var sampleTime = Mathf.Min(time, Duration);
                clip.SampleAnimation(avatar, sampleTime);
                if (reflectedAvatar != null)
                    clip.SampleAnimation(reflectedAvatar, sampleTime);
            }

            /// <summary>鏡像を作り、本体の各パーツの表示設定を保存する。</summary>
            public void CreateReflection(Transform playbackSpace)
            {
                reflectedAvatar = Object.Instantiate(avatar, playbackSpace, false);
                reflectedAvatar.name = "Reflected Avatar";
                clip.SampleAnimation(reflectedAvatar, 0);
                renderers = avatar.GetComponentsInChildren<Renderer>(true);
                renderingWasOff = new bool[renderers.Length];
                for (var index = 0; index < renderers.Length; index++)
                    renderingWasOff[index] = renderers[index].forceRenderingOff;
            }

            /// <summary>鏡視点で本体を隠し、他の視点に戻すと各パーツの初期設定を復元する。</summary>
            public void UpdateSourceVisibility(bool hideSource)
            {
                for (var index = 0; index < renderers.Length; index++)
                {
                    if (renderers[index] != null)
                        renderers[index].forceRenderingOff = hideSource || renderingWasOff[index];
                }
            }
        }

        private float elapsed;
        private float duration = -1;
        private AudioSource musicSource;
        private RectTransform beatCountPanel;
        private TextMeshProUGUI beatCountLabel;
        private int displayedCount;
        private bool primaryButtonWasPressed;
        private bool secondaryButtonWasPressed;
        private bool floorButtonWasPressed;
        private MeshRenderer floorRenderer;
        private DanceStudioDimensions studioDimensions;
        private Material checkerFloorMaterial;
        private Viewpoint viewpoint;
        private Vector3 thirdPersonHeading;
        private MeshRenderer followedHeadRenderer;
        private ShadowCastingMode followedHeadShadowMode;
        private Transform mirrorPlane;
        private float mirrorCameraDepth;
#if UNITY_EDITOR
        private UniversalAdditionalCameraData cameraData;
        private bool xrRenderingEnabled;
#endif

        public bool IsPlaying { get; private set; }

        /// <summary>共通の音源・床材・追従先の頭部を取得し、全体の再生時間を決める。</summary>
        private void Awake()
        {
            musicSource = GetComponent<AudioSource>();
            floorRenderer = studio.Find("Floor").GetComponent<MeshRenderer>();
            studioDimensions = studio.GetComponent<DanceStudioDimensions>();
            checkerFloorMaterial = floorRenderer.sharedMaterial;

            // 頭部モデルがある場合は、視点切り替え後に戻せるよう初期の影設定を記録する。
            var headModel = eyes.parent.Find("Head Model");
            if (headModel != null && headModel.TryGetComponent(out followedHeadRenderer))
                followedHeadShadowMode = followedHeadRenderer.shadowCastingMode;

            // 旧形式のシーンでは、保存済みの1組を新しい配列として扱う。
            if (recordings.Length == 0 && legacyAvatar != null && legacyClip != null)
                recordings = new[] { new AvatarRecording(legacyAvatar, legacyClip) };

            // Inspectorで追加途中の組を除き、すべての収録が終了する時刻を求める。
            foreach (var recording in recordings)
            {
                if (recording?.IsConfigured == true)
                    duration = Mathf.Max(duration, recording.Duration);
            }
        }

        /// <summary>開始姿勢を適用し、ボタン入力を待つ。</summary>
        private void OnEnable()
        {
#if UNITY_EDITOR
            cameraData = viewCamera.GetUniversalAdditionalCameraData();
            xrRenderingEnabled = cameraData.allowXRRendering;
            UpdateEditorDisplay();
#endif
            Application.onBeforeRender += AlignBeforeRender;
            // 再生オブジェクトの向きから、三人称カメラを置く水平軸を固定する。
            thirdPersonHeading = Quaternion.Euler(0, transform.eulerAngles.y, 0) * Vector3.forward;
            ApplyPose(0);
            // 初回だけ、開始姿勢の頭の位置を基準に鏡像と鏡枠を作る。
            if (mirrorPlane == null)
                CreateMirror();
            mirrorPlane.gameObject.SetActive(true);
            UpdateSourceVisibility();
            playButton.gameObject.SetActive(true);
            FollowAvatar();
        }

        /// <summary>再生ボタンから呼び出し、モーションと楽曲を先頭から1回再生する。</summary>
        public void PlayFromStart()
        {
            // 再生中や無効化中の入力では、再生位置を変えない。
            if (IsPlaying || !isActiveAndEnabled || duration < 0)
                return;

            elapsed = 0;
            ApplyPose(elapsed);
            // 楽曲未設定のシーンでも、モーションは再生する。
            if (musicSource != null && musicSource.isActiveAndEnabled && musicSource.clip != null)
                musicSource.Play();
            IsPlaying = true;
            playButton.gameObject.SetActive(false);
            UpdateBeatCount();
        }

        /// <summary>再生時刻を保ったまま視点を切り替え、ボタンに現在の視点を表示する。</summary>
        public void ToggleViewpoint()
        {
            // 既存の一人称と三人称の後に鏡視点を追加し、次の入力で一人称に戻る。
            viewpoint = viewpoint switch
            {
                Viewpoint.FirstPerson => Viewpoint.ThirdPerson,
                Viewpoint.ThirdPerson => Viewpoint.Mirror,
                _ => Viewpoint.FirstPerson
            };
            viewpointLabel.text = viewpoint switch
            {
                Viewpoint.ThirdPerson => "Third Person  (B)",
                Viewpoint.Mirror => "Mirror  (B)",
                _ => "First Person  (B)"
            };
            UpdateSourceVisibility();
            FollowAvatar();
        }

        /// <summary>床のマテリアルだけを切り替え、現在の床の種類をボタンに表示する。</summary>
        public void ToggleFloor()
        {
            // 市松模様のときは木目に切り替え、木目のときは市松模様に戻す。
            var useOak = floorRenderer.sharedMaterial == checkerFloorMaterial;
            floorRenderer.sharedMaterial = useOak ? oakFloorMaterial : checkerFloorMaterial;
            // 切り替えた床材に合わせ、寸法に応じた市松模様のUV設定を適用または解除する。
            if (studioDimensions != null)
                studioDimensions.RefreshFloorPattern();
            floorLabel.text = useOak ? OakFloorLabel : CheckerFloorLabel;
        }

        /// <summary>PICO右手のAとBを再生と視点切り替えに、左手のXを床面切り替えに対応させる。</summary>
        private void Update()
        {
#if UNITY_EDITOR
            UpdateEditorDisplay();
#endif
            var controller = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            HandleButton(controller, CommonUsages.primaryButton, playButton, ref primaryButtonWasPressed);
            HandleButton(controller, CommonUsages.secondaryButton, viewpointButton, ref secondaryButtonWasPressed);
            var leftController = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            HandleButton(leftController, CommonUsages.primaryButton, floorButton, ref floorButtonWasPressed);
        }

        /// <summary>有効なボタンを押した瞬間だけクリックとして扱い、長押し時の連続操作を防ぐ。</summary>
        private static void HandleButton(InputDevice controller, InputFeatureUsage<bool> usage, Button button,
            ref bool wasPressed)
        {
            var pressed = controller.TryGetFeatureValue(usage, out var value) && value;
            if (pressed && !wasPressed && button.isActiveAndEnabled && button.IsInteractable())
                button.onClick.Invoke();
            wasPressed = pressed;
        }

        /// <summary>共通の時刻で各アバターを更新し、基準アバターにカメラを追従させる。</summary>
        private void LateUpdate()
        {
            if (IsPlaying)
            {
                elapsed = Mathf.Min(elapsed + Time.deltaTime, duration);
                ApplyPose(elapsed);
                // 最長のクリップが終わった時点で楽曲も止め、次の再生を受け付ける。
                if (elapsed >= duration)
                {
                    if (musicSource != null)
                        musicSource.Stop();
                    IsPlaying = false;
                    playButton.gameObject.SetActive(true);
                }
            }

            UpdateBeatCount();
            FollowAvatar();
        }

        /// <summary>曲の先頭を起点に、経過した拍数を開始カウントから1〜8に折り返す。</summary>
        internal static int GetBeatCount(double songSeconds, float bpm, int startCount)
        {
            var elapsedBeats = (int)(System.Math.Floor(songSeconds * bpm / 60d) % CountLength);
            return (elapsedBeats + Mathf.Clamp(startCount, 1, CountLength) - 1) % CountLength + 1;
        }

        /// <summary>楽曲のサンプル位置から表示を更新し、音源が止まったら隠す。</summary>
        private void UpdateBeatCount()
        {
            var clip = musicSource != null ? musicSource.clip : null;
            if (!IsPlaying || bpm <= 0f || float.IsNaN(bpm) || float.IsInfinity(bpm) ||
                clip == null || !musicSource.isPlaying)
            {
                HideBeatCount();
                return;
            }

            // 有効な設定で初めて再生したときに、現在のXRカメラへ表示を追加する。
            if (beatCountPanel == null)
                CreateBeatCountPanel();

            var songSeconds = (double)musicSource.timeSamples / clip.frequency;
            var count = GetBeatCount(songSeconds, bpm, startCount);
            // 同じ拍の間は文字の更新を省き、画面サイズに合わせてパネルの位置を更新する。
            if (count != displayedCount)
            {
                beatCountLabel.text = count.ToString();
                displayedCount = count;
            }

            beatCountPanel.position = viewCamera.ViewportToWorldPoint(new Vector3(0.17f, 0.83f, 0.6f));
            if (!beatCountPanel.gameObject.activeSelf)
                beatCountPanel.gameObject.SetActive(true);
        }

        /// <summary>XRカメラの子に、背景と数字だけを持つワールド空間Canvasを作る。</summary>
        private void CreateBeatCountPanel()
        {
            var panel = new GameObject("Beat Count", typeof(RectTransform), typeof(Canvas));
            beatCountPanel = panel.GetComponent<RectTransform>();
            beatCountPanel.SetParent(viewCamera.transform, false);
            beatCountPanel.sizeDelta = new Vector2(96f, 96f);
            beatCountPanel.localScale = Vector3.one * 0.00065f;

            var canvas = panel.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = viewCamera;

            var background = new GameObject("Background", typeof(RectTransform), typeof(Image));
            StretchToPanel(background.GetComponent<RectTransform>());
            var image = background.GetComponent<Image>();
            image.color = new Color(0.07f, 0.18f, 0.23f, 1f);
            image.raycastTarget = false;

            var label = new GameObject("Count", typeof(RectTransform), typeof(TextMeshProUGUI));
            StretchToPanel(label.GetComponent<RectTransform>());
            beatCountLabel = label.GetComponent<TextMeshProUGUI>();
            beatCountLabel.font = TMP_Settings.defaultFontAsset;
            beatCountLabel.fontSize = 64;
            beatCountLabel.alignment = TextAlignmentOptions.Center;
            beatCountLabel.color = Color.white;
            beatCountLabel.raycastTarget = false;
        }

        /// <summary>表示要素の四辺をカウントパネルに揃える。</summary>
        private void StretchToPanel(RectTransform rect)
        {
            rect.SetParent(beatCountPanel, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        /// <summary>生成済みのパネルを次回の再生に備えて隠す。</summary>
        private void HideBeatCount()
        {
            if (beatCountPanel != null && beatCountPanel.gameObject.activeSelf)
                beatCountPanel.gameObject.SetActive(false);
        }

        /// <summary>設定済みの各組に同じ再生時刻を渡す。</summary>
        private void ApplyPose(float time)
        {
            foreach (var recording in recordings)
            {
                if (recording?.IsConfigured == true)
                    recording.ApplyPose(time);
            }
        }

        /// <summary>スタジオ中央に鏡面を固定し、鏡像と床から天井までの枠を配置する。</summary>
        private void CreateMirror()
        {
            var pose = GetMirrorPose(studio.Find("Floor").GetComponent<BoxCollider>());
            mirrorPlane = new GameObject("Mirror Plane").transform;
            mirrorPlane.SetParent(transform, false);
            mirrorPlane.SetPositionAndRotation(pose.position, pose.rotation);
            mirrorCameraDepth = mirrorPlane.InverseTransformPoint(eyes.parent.position).z;

            // 鏡面の座標系で奥行きだけを反転する。クリップのルート移動と全ボーンに同じ反射がかかる。
            var reflection = new GameObject("Reflection Space").transform;
            reflection.SetParent(mirrorPlane, false);
            reflection.localScale = new Vector3(1, 1, -1);
            var playbackSpace = new GameObject("Reflected Playback Space").transform;
            playbackSpace.SetParent(reflection, false);
            playbackSpace.localPosition = mirrorPlane.InverseTransformPoint(transform.position);
            playbackSpace.localRotation = Quaternion.Inverse(pose.rotation) * transform.rotation;
            // 各アバターのローカル座標を共通の反射空間にコピーする。
            foreach (var recording in recordings)
            {
                if (recording?.IsConfigured == true)
                    recording.CreateReflection(playbackSpace);
            }

            var color = CreateMirrorMarkerColor();
            foreach (var (name, position, scale) in GetMirrorMarkers(mirrorPlane.worldToLocalMatrix))
                CreateMirrorMarker(name, position, scale, color);
        }

        /// <summary>前後の壁から等距離になる床の中央上面を、鏡面の原点にする。</summary>
        private Pose GetMirrorPose(BoxCollider floor)
        {
            var position = floor.transform.TransformPoint(floor.center + Vector3.up * (floor.size.y * 0.5f));
            return new Pose(position, Quaternion.LookRotation(studio.forward));
        }

        /// <summary>室内側の壁・床・天井に沿う4本の鏡枠の位置と寸法を返す。</summary>
        private IEnumerable<(string Name, Vector3 Position, Vector3 Scale)> GetMirrorMarkers(Matrix4x4 worldToMirror)
        {
            // 編集中にマテリアルやスタジオの部品が未設定なら、枠は描画しない。
            if (mirrorMarkerMaterial == null)
                yield break;

            var leftWall = studio.Find("Walls/Left Wall");
            var rightWall = studio.Find("Walls/Right Wall");
            var ceilingObject = studio.Find("Ceiling");
            if (leftWall == null || !leftWall.TryGetComponent<BoxCollider>(out var left) ||
                rightWall == null || !rightWall.TryGetComponent<BoxCollider>(out var right) ||
                ceilingObject == null || !ceilingObject.TryGetComponent<BoxCollider>(out var ceiling))
            {
                yield break;
            }

            var leftEdge = GetWallInnerEdge(left, 1, worldToMirror);
            var rightEdge = GetWallInnerEdge(right, -1, worldToMirror);
            var underside = ceiling.center - Vector3.up * (ceiling.size.y * 0.5f);
            var frameHeight = worldToMirror.MultiplyPoint3x4(ceilingObject.TransformPoint(underside)).y;
            var frameCenter = (leftEdge + rightEdge) * 0.5f;
            const float thickness = 0.045f;
            var horizontal = new Vector3(rightEdge - leftEdge, thickness, thickness);
            var vertical = new Vector3(thickness, frameHeight, thickness);
            yield return ("Floor Marker", new Vector3(frameCenter, thickness * 0.5f, 0), horizontal);
            yield return ("Top Marker", new Vector3(frameCenter, frameHeight - thickness * 0.5f, 0), horizontal);
            yield return ("Left Marker", new Vector3(leftEdge + thickness * 0.5f, frameHeight * 0.5f, 0), vertical);
            yield return ("Right Marker", new Vector3(rightEdge - thickness * 0.5f, frameHeight * 0.5f, 0), vertical);
        }

        /// <summary>左右の壁から、室内側の表面の横位置を鏡面の座標で求める。</summary>
        private static float GetWallInnerEdge(BoxCollider wall, float inwardDirection, Matrix4x4 worldToMirror)
        {
            var edge = wall.center + Vector3.right * (wall.size.x * 0.5f * inwardDirection);
            return worldToMirror.MultiplyPoint3x4(wall.transform.TransformPoint(edge)).x;
        }

        /// <summary>鏡枠のマテリアルを複製せず、部材の表示色を設定する。</summary>
        private static MaterialPropertyBlock CreateMirrorMarkerColor()
        {
            var color = new MaterialPropertyBlock();
            color.SetColor("_BaseColor", new Color(0.05f, 0.65f, 0.62f));
            return color;
        }

#if UNITY_EDITOR
        /// <summary>Sceneビュー用に鏡面の位置・反射行列・枠の描画情報を渡す。</summary>
        public bool TryGetMirrorPreview(out Matrix4x4 reflection,
            out IEnumerable<(Matrix4x4 Matrix, Material Material, MaterialPropertyBlock Properties)> frame)
        {
            reflection = default;
            frame = null;
            // シーンでスタジオを設定する途中は、鏡面の描画を保留する。
            var floorTransform = studio != null ? studio.Find("Floor") : null;
            if (!isActiveAndEnabled || floorTransform == null || !floorTransform.TryGetComponent<BoxCollider>(out var floor))
                return false;

            var pose = GetMirrorPose(floor);
            var mirrorToWorld = transform.localToWorldMatrix * Matrix4x4.TRS(
                transform.InverseTransformPoint(pose.position), Quaternion.Inverse(transform.rotation) * pose.rotation,
                Vector3.one);
            reflection = mirrorToWorld * Matrix4x4.Scale(new Vector3(1, 1, -1)) * mirrorToWorld.inverse;
            frame = GetMirrorPreviewFrame(mirrorToWorld);
            return true;
        }

        /// <summary>再生時と同じ位置、寸法、色を使って確認用の鏡枠を描画する。</summary>
        private IEnumerable<(Matrix4x4, Material, MaterialPropertyBlock)> GetMirrorPreviewFrame(Matrix4x4 mirrorToWorld)
        {
            var color = CreateMirrorMarkerColor();
            foreach (var (_, position, scale) in GetMirrorMarkers(mirrorToWorld.inverse))
                yield return (mirrorToWorld * Matrix4x4.TRS(position, Quaternion.identity, scale), mirrorMarkerMaterial, color);
        }

        /// <summary>編集時も新旧両方の収録設定から、鏡像を表示するアバターを取得する。</summary>
        public IEnumerable<GameObject> GetMirrorPreviewAvatars()
        {
            if (recordings.Length == 0 && legacyAvatar != null && legacyClip != null)
                yield return legacyAvatar;

            foreach (var recording in recordings)
            {
                if (recording?.IsConfigured == true)
                    yield return recording.Avatar;
            }
        }
#endif

        /// <summary>枠の部材を表示専用のメッシュとして配置する。</summary>
        private void CreateMirrorMarker(string markerName, Vector3 position, Vector3 scale, MaterialPropertyBlock color)
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
            marker.name = markerName;
            marker.transform.SetParent(mirrorPlane, false);
            marker.transform.localPosition = position;
            marker.transform.localScale = scale;
            var collider = marker.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            var markerRenderer = marker.GetComponent<Renderer>();
            markerRenderer.sharedMaterial = mirrorMarkerMaterial;
            markerRenderer.SetPropertyBlock(color);
        }

        /// <summary>鏡視点では本体を隠し、一人称では追従先の頭部がカメラを遮らないようにする。</summary>
        private void UpdateSourceVisibility()
        {
            var hideSource = isActiveAndEnabled && viewpoint == Viewpoint.Mirror;
            foreach (var recording in recordings)
            {
                if (recording?.IsConfigured == true)
                    recording.UpdateSourceVisibility(hideSource);
            }

            // 一人称の間だけ自分の頭部を影のみにして、他の視点や無効化時は元の設定に戻す。
            if (followedHeadRenderer != null)
            {
                followedHeadRenderer.shadowCastingMode = isActiveAndEnabled && viewpoint == Viewpoint.FirstPerson
                    ? ShadowCastingMode.ShadowsOnly
                    : followedHeadShadowMode;
            }
        }

        /// <summary>描画直前のHMD追跡更新後に、アバターに合わせてカメラの姿勢を調整する。</summary>
        [BeforeRenderOrder(100)]
        private void AlignBeforeRender()
        {
            FollowAvatar();
        }

#if UNITY_EDITOR
        /// <summary>HMDが未接続の間は、Gameビューを通常のカメラで描画する。</summary>
        private void UpdateEditorDisplay()
        {
            var headset = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            var hasTracking = headset.TryGetFeatureValue(CommonUsages.isTracked, out var tracked) && tracked;
            if (headset.name == "PICO Live Preview HMD")
            {
                // Live Previewは未接続でも装着中を返す。床基準の目の位置が届いてからXR描画に切り替える。
                hasTracking = headset.TryGetFeatureValue(CommonUsages.centerEyePosition, out var position) &&
                    position.sqrMagnitude > 0.000001f;
            }

            cameraData.allowXRRendering = xrRenderingEnabled && hasTracking;
        }
#endif

        /// <summary>視点に応じてXR Originを調整し、HMDの並進を相殺する。</summary>
        private void FollowAvatar()
        {
            var targetPosition = eyes.position;
            if (viewpoint == Viewpoint.Mirror)
            {
                // 頭ボーンの位置から横と高さを取り、奥行きは再生開始位置に固定する。
                var head = mirrorPlane.InverseTransformPoint(eyes.parent.position);
                targetPosition = mirrorPlane.TransformPoint(new Vector3(head.x, head.y, mirrorCameraDepth));
                // XR Originは鏡の正面を向け、HMDのヨー・ピッチ・ロールをそのまま重ねる。
                xrOrigin.rotation = mirrorPlane.rotation;
            }
            else if (viewpoint == Viewpoint.ThirdPerson)
            {
                // 頭の付け根の位置に追従し、首が回ってもカメラのオフセットは回さない。
                var headPosition = eyes.parent.position;
                targetPosition = headPosition - thirdPersonHeading * thirdPersonDistance + Vector3.up * thirdPersonHeight;
                var bodyCenter = headPosition - Vector3.up * ThirdPersonAimBelowHead;
                // XR Originは基準の構図に向け、HMDの回転は子カメラのローカル回転としてそのまま重ねる。
                xrOrigin.rotation = Quaternion.LookRotation(bodyCenter - targetPosition);
            }
            else
            {
                // 一人称では目のワールド回転を基準にして、HMDのローカル回転を重ねる。
                xrOrigin.rotation = eyes.rotation;
            }

            xrOrigin.position += targetPosition - viewCamera.transform.position;
        }

        /// <summary>コンポーネントを無効化したときにモーションと楽曲の再生を終了する。</summary>
        private void OnDisable()
        {
            Application.onBeforeRender -= AlignBeforeRender;
            if (musicSource != null)
                musicSource.Stop();
#if UNITY_EDITOR
            if (cameraData != null)
                cameraData.allowXRRendering = xrRenderingEnabled;
#endif
            IsPlaying = false;
            HideBeatCount();
            if (mirrorPlane != null)
            {
                mirrorPlane.gameObject.SetActive(false);
                UpdateSourceVisibility();
            }
        }

        /// <summary>XRカメラに追加した表示を、再生コンポーネントの破棄時に取り除く。</summary>
        private void OnDestroy()
        {
            if (beatCountPanel != null)
                Destroy(beatCountPanel.gameObject);
        }
    }
}
