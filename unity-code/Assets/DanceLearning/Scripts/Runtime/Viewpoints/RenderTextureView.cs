using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace DanceLearning
{
    /// <summary>XRカメラと同じ姿勢から撮影し、画角を指定できる前方の映像パネルを表示する。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class RenderTextureView : MonoBehaviour
    {
        private const int TextureWidth = 1280;
        private const int TextureHeight = 720;

        [SerializeField, Tooltip("現在の視点を前方のスクリーンに表示する。オフにすると通常のXR表示に戻る。")]
        private bool useRenderTexture;
        [SerializeField, Range(20f, 120f), Tooltip("スクリーンに映すカメラの垂直画角（度）。")]
        private float verticalFieldOfView = 70.9f;

        private Camera xrCamera;
        private Camera captureCamera;
        private GameObject screen;
        private RenderTexture texture;
        private int originalMask;
        private CameraClearFlags originalClearFlags;
        private Color originalBackground;
        private bool activationAttempted;

        /// <summary>XR Originが使用中のカメラを取得する。</summary>
        private void Awake()
        {
            xrCamera = GetComponent<Camera>();
        }

        /// <summary>Inspectorの切り替えと画角の変更を実行中にも反映する。</summary>
        private void LateUpdate()
        {
            if (!useRenderTexture || !xrCamera.isActiveAndEnabled)
            {
                StopPresentation();
                return;
            }

            // 確保できなかった場合は直接表示を続け、再びオンにしたときにだけ確保を試す。
            if (!activationAttempted)
                StartPresentation();

            if (captureCamera != null)
                captureCamera.fieldOfView = Mathf.Clamp(verticalFieldOfView, 20f, 120f);
        }

        /// <summary>片眼用の撮影カメラと表示パネルを用意し、XR側をUIの描画に切り替える。</summary>
        private void StartPresentation()
        {
            activationAttempted = true;
            var uiLayer = LayerMask.NameToLayer("UI");
            var uiMask = 1 << uiLayer;
            texture = new RenderTexture(TextureWidth, TextureHeight, 24, RenderTextureFormat.ARGB32)
            {
                name = "Dance View Texture"
            };
            if (!texture.Create())
            {
                Destroy(texture);
                texture = null;
                return;
            }

            originalMask = xrCamera.cullingMask;
            originalClearFlags = xrCamera.clearFlags;
            originalBackground = xrCamera.backgroundColor;

            // 子カメラはXRカメラの位置・向きだけを引き継ぐ。描画直前の追跡更新にも追従する。
            var capture = new GameObject("Render Texture Camera", typeof(Camera));
            capture.transform.SetParent(transform, false);
            captureCamera = capture.GetComponent<Camera>();
            captureCamera.CopyFrom(xrCamera);
            captureCamera.stereoTargetEye = StereoTargetEyeMask.None;
            captureCamera.GetUniversalAdditionalCameraData().allowXRRendering = false;
            captureCamera.usePhysicalProperties = false;
            captureCamera.ResetProjectionMatrix();
            captureCamera.ResetWorldToCameraMatrix();
            captureCamera.clearFlags = CameraClearFlags.SolidColor;
            captureCamera.backgroundColor = Color.black;
            captureCamera.cullingMask = originalMask & ~uiMask;
            captureCamera.depth = xrCamera.depth - 1f;
            captureCamera.targetTexture = texture;
            captureCamera.aspect = (float)TextureWidth / TextureHeight;

            CreateScreen(uiLayer);
            // 再生UIは従来のカメラで描画するので、画角を変えても表示位置とボタンの判定がずれない。
            xrCamera.cullingMask = uiMask;
            xrCamera.clearFlags = CameraClearFlags.SolidColor;
            xrCamera.backgroundColor = Color.black;
        }

        /// <summary>テクスチャと同じ縦横比のスクリーンを、操作パネルより奥に配置する。</summary>
        private void CreateScreen(int uiLayer)
        {
            screen = new GameObject("Render Texture Screen", typeof(RectTransform), typeof(Canvas), typeof(RawImage));
            screen.layer = uiLayer;
            var rect = (RectTransform)screen.transform;
            rect.SetParent(transform, false);
            rect.localPosition = Vector3.forward * 2f;
            rect.localScale = Vector3.one * 0.0015f;
            rect.sizeDelta = new Vector2(TextureWidth, TextureHeight);

            var canvas = screen.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = -1;
            var image = screen.GetComponent<RawImage>();
            image.texture = texture;
            image.raycastTarget = false;
        }

        /// <summary>直接表示に戻し、撮影用のオブジェクトとテクスチャを解放する。</summary>
        private void StopPresentation()
        {
            activationAttempted = false;
            if (texture == null)
                return;

            xrCamera.cullingMask = originalMask;
            xrCamera.clearFlags = originalClearFlags;
            xrCamera.backgroundColor = originalBackground;
            // Destroyがフレーム末尾に実行されるまで、撮影とパネル描画を停止する。
            captureCamera.enabled = false;
            captureCamera.targetTexture = null;
            screen.SetActive(false);
            Destroy(captureCamera.gameObject);
            Destroy(screen);
            texture.Release();
            Destroy(texture);
            captureCamera = null;
            screen = null;
            texture = null;
        }

        /// <summary>コンポーネントの無効化やシーンの終了でもパネルを取り除く。</summary>
        private void OnDisable()
        {
            StopPresentation();
        }
    }
}
