using UnityEngine;
using UnityEngine.InputSystem;

namespace FableTerrain
{
    /// <summary>
    /// Play-mode test camera: WASD to move, E/Q up/down, Shift for speed,
    /// hold right mouse button to look. Uses the new Input System directly
    /// so it works without any actions asset.
    /// </summary>
    public class FlyCamera : MonoBehaviour
    {
        public float moveSpeed = 40f;
        public float fastMultiplier = 5f;
        public float lookSensitivity = 0.12f;

        float _yaw;
        float _pitch;

        void OnEnable()
        {
            Vector3 euler = transform.eulerAngles;
            _yaw = euler.y;
            _pitch = euler.x > 180f ? euler.x - 360f : euler.x;
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard == null || mouse == null)
                return;

            bool looking = mouse.rightButton.isPressed;
            Cursor.lockState = looking ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !looking;

            if (looking)
            {
                Vector2 delta = mouse.delta.ReadValue();
                _yaw += delta.x * lookSensitivity;
                _pitch = Mathf.Clamp(_pitch - delta.y * lookSensitivity, -89f, 89f);
                transform.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
            }

            Vector3 move = Vector3.zero;
            if (keyboard.wKey.isPressed) move += transform.forward;
            if (keyboard.sKey.isPressed) move -= transform.forward;
            if (keyboard.dKey.isPressed) move += transform.right;
            if (keyboard.aKey.isPressed) move -= transform.right;
            if (keyboard.eKey.isPressed) move += Vector3.up;
            if (keyboard.qKey.isPressed) move -= Vector3.up;

            float speed = moveSpeed * (keyboard.leftShiftKey.isPressed ? fastMultiplier : 1f);
            transform.position += move.normalized * (speed * Time.deltaTime);
        }
    }
}
