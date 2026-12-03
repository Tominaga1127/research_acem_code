using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;
using InputDevice = UnityEngine.XR.InputDevice;

namespace DanceLearning
{
    /// <summary>XRコントローラーの照準と各ボタンを、再生パネルと共通の操作に変換する。</summary>
    internal sealed class PlaybackControllerInput : IDisposable
    {
        private readonly DancePlayback playback;
        private readonly PlaybackControls controls;
        private readonly Transform view;
        private readonly Transform trackingSpace;
        private ControllerAimVisual aimVisual;
        // Starter Assetsと同じOpenXRの照準姿勢を取得し、実行環境に応じて機器の姿勢で補う。
        private readonly InputAction aimPosition = new("Playback Aim Position", InputActionType.Value,
            "<XRController>{RightHand}/pointerPosition", expectedControlType: "Vector3");
        private readonly InputAction aimRotation = new("Playback Aim Rotation", InputActionType.Value,
            "<XRController>{RightHand}/pointerRotation", expectedControlType: "Quaternion");
        private bool playPressed;
        private bool viewpointPressed;
        private bool floorPressed;
        private bool triggerPressed;
        private bool gripPressed;
        private bool controllerDrag;
        private bool stickLatched;

        internal PlaybackControllerInput(DancePlayback playback, PlaybackControls controls, Transform view)
        {
            this.playback = playback;
            this.controls = controls;
            this.view = view;
            trackingSpace = view.parent;
        }

        /// <summary>照準の入力を有効にする。</summary>
        internal void Enable()
        {
            aimPosition.Enable();
            aimRotation.Enable();
        }

        /// <summary>照準とドラッグを解除し、入力の読み取りを止める。</summary>
        internal void Disable()
        {
            controllerDrag = false;
            aimVisual?.Hide();
            aimPosition.Disable();
            aimRotation.Disable();
        }

        /// <summary>ボタンの押し始めとスティック操作を処理してから、レイを更新する。</summary>
        internal void Update()
        {
            var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            if (WasJustPressed(ReadButton(right, CommonUsages.primaryButton), ref playPressed))
                playback.TogglePlayback();
            if (WasJustPressed(ReadButton(right, CommonUsages.secondaryButton), ref viewpointPressed))
                playback.ToggleViewpoint();
            if (WasJustPressed(ReadButton(left, CommonUsages.primaryButton), ref floorPressed))
                playback.ToggleFloor();

            right.TryGetFeatureValue(CommonUsages.primary2DAxis, out var stick);
            var speedDirection = ReadSpeedStep(stick.y, ref stickLatched);
            if (speedDirection != 0)
                playback.ChangeSpeed(speedDirection);

            UpdatePointer(right);
        }

        /// <summary>スティックが中央に戻るまで、上下どちらに倒しても次の段階を入力しない。</summary>
        internal static int ReadSpeedStep(float vertical, ref bool latched)
        {
            var magnitude = Mathf.Abs(vertical);
            if (magnitude <= 0.25f)
                latched = false;
            if (latched || magnitude < 0.65f)
                return 0;
            latched = true;
            return vertical > 0f ? 1 : -1;
        }

        /// <summary>トリガーでドラッグを開始し、グリップではレイの位置を直接端点にする。</summary>
        private void UpdatePointer(InputDevice device)
        {
            var trigger = ReadButton(device, CommonUsages.triggerButton, CommonUsages.trigger);
            var triggerDown = WasJustPressed(trigger, ref triggerPressed);
            var gripDown = WasJustPressed(ReadButton(device, CommonUsages.gripButton, CommonUsages.grip), ref gripPressed);
            var hasRay = TryGetRay(device, out var ray);
            if (controllerDrag && (!trigger || !hasRay))
            {
                playback.EndSeek();
                controllerDrag = false;
            }

            var fraction = 0f;
            var hovering = false;
            var hasTrackPosition = hasRay && controls.TryGetAim(ray, controllerDrag, out fraction, out hovering);
            if (gripDown && hovering)
                playback.MarkRangePoint(fraction);

            if (controllerDrag && hasTrackPosition)
                playback.SeekTo(fraction);
            else if (triggerDown && hovering)
                controllerDrag = playback.BeginSeek(fraction);
            else if (triggerDown && hasRay)
                controls.ClickAimedButton(ray);
        }

        /// <summary>カメラとXR Originの更新後に、操作と同じ照準レイで線と先端を描画する。</summary>
        internal void RefreshAim()
        {
            var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (!TryGetRay(right, out var ray))
            {
                aimVisual?.Hide();
                controls.ShowAim(false, 0f);
                return;
            }

            aimVisual ??= new ControllerAimVisual(trackingSpace);
            aimVisual.Show(ray, controls, view.right);
            controls.TryGetAim(ray, false, out var fraction, out var hovering);
            controls.ShowAim(hovering, fraction);
        }

        /// <summary>追跡空間の照準姿勢を、Canvasと同じワールド空間に変換する。</summary>
        private bool TryGetRay(InputDevice device, out Ray ray)
        {
            ray = default;
            if (!device.isValid || (device.TryGetFeatureValue(CommonUsages.isTracked, out var tracked) && !tracked))
                return false;

            Vector3 position;
            var rotation = aimRotation.ReadValue<Quaternion>();
            if (aimPosition.controls.Count > 0 && aimRotation.controls.Count > 0 &&
                Quaternion.Dot(rotation, rotation) > 0.5f)
                position = aimPosition.ReadValue<Vector3>();
            else if (!device.TryGetFeatureValue(CommonUsages.devicePosition, out position) ||
                !device.TryGetFeatureValue(CommonUsages.deviceRotation, out rotation))
                return false;

            ray = new Ray(trackingSpace.TransformPoint(position),
                trackingSpace.TransformDirection(rotation * Vector3.forward));
            return true;
        }

        private static bool ReadButton(InputDevice device, InputFeatureUsage<bool> usage)
        {
            return device.TryGetFeatureValue(usage, out var pressed) && pressed;
        }

        /// <summary>押下フラグが無い機器では、対応するアナログ入力の深さで判定する。</summary>
        private static bool ReadButton(InputDevice device, InputFeatureUsage<bool> button, InputFeatureUsage<float> axis)
        {
            return device.TryGetFeatureValue(button, out var pressed)
                ? pressed
                : device.TryGetFeatureValue(axis, out var value) && value >= 0.65f;
        }

        private static bool WasJustPressed(bool pressed, ref bool wasPressed)
        {
            var pressedThisFrame = pressed && !wasPressed;
            wasPressed = pressed;
            return pressedThisFrame;
        }

        /// <summary>実行時に生成した照準アクションを解放する。</summary>
        public void Dispose()
        {
            aimPosition.Dispose();
            aimRotation.Dispose();
            aimVisual?.Dispose();
        }
    }
}
