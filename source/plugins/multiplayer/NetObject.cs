using UnityEngine;

namespace PPMultiplayer
{
    // Attached to every synced object. The owner simulates physics and streams limb transforms;
    // everyone else follows those transforms (kinematic) until they grab it and take ownership.
    public class NetObject : MonoBehaviour
    {
        public string Id;
        public string Owner;
        public string Asset;
        public bool DeletedByNetwork;
        public bool Remote;          // true = following someone else's simulation
        public float LastUseSent;
        public float LastClaimTime = -10f;
        public string LastClaimer = "";

        public Rigidbody2D[] Bodies;
        bool[] originalKinematic;
        Vector2[] targetPos;
        float[] targetRot;
        bool hasTarget;

        public void Init()
        {
            Bodies = GetComponentsInChildren<Rigidbody2D>(true);
            originalKinematic = new bool[Bodies.Length];
            targetPos = new Vector2[Bodies.Length];
            targetRot = new float[Bodies.Length];
            for (int i = 0; i < Bodies.Length; i++)
            {
                if (Bodies[i] == null) continue;
                originalKinematic[i] = Bodies[i].isKinematic;
                targetPos[i] = Bodies[i].position;
                targetRot[i] = Bodies[i].rotation;
            }
        }

        public int IndexOf(Rigidbody2D rb)
        {
            if (Bodies == null) return -1;
            for (int i = 0; i < Bodies.Length; i++) if (Bodies[i] == rb) return i;
            return -1;
        }

        public void SetRemote(bool remote)
        {
            if (Bodies == null) Init();
            Remote = remote;
            for (int i = 0; i < Bodies.Length; i++)
            {
                var rb = Bodies[i];
                if (rb == null) continue;
                if (remote)
                {
                    rb.velocity = Vector2.zero;
                    rb.angularVelocity = 0f;
                    rb.isKinematic = true;
                    targetPos[i] = rb.position;
                    targetRot[i] = rb.rotation;
                }
                else
                {
                    rb.isKinematic = originalKinematic[i];
                    rb.velocity = Vector2.zero;
                    rb.angularVelocity = 0f;
                }
            }
            hasTarget = false;
        }

        public void SetTargets(System.Collections.Generic.List<object> flat, int start)
        {
            // flat: [id, x, y, r, x, y, r, ...]
            if (Bodies == null) return;
            int n = (flat.Count - start) / 3;
            if (n > Bodies.Length) n = Bodies.Length;
            for (int i = 0; i < n; i++)
            {
                targetPos[i] = new Vector2(Json.F(flat[start + i * 3]), Json.F(flat[start + i * 3 + 1]));
                targetRot[i] = Json.F(flat[start + i * 3 + 2]);
            }
            hasTarget = true;
        }

        public void Follow(float t)
        {
            if (!Remote || !hasTarget || Bodies == null) return;
            for (int i = 0; i < Bodies.Length; i++)
            {
                var rb = Bodies[i];
                if (rb == null) continue;
                Vector2 p = rb.position;
                if ((p - targetPos[i]).sqrMagnitude > 25f)
                {
                    rb.position = targetPos[i];
                    rb.rotation = targetRot[i];
                    continue;
                }
                rb.MovePosition(Vector2.Lerp(p, targetPos[i], t));
                rb.MoveRotation(Mathf.LerpAngle(rb.rotation, targetRot[i], t));
            }
        }

        public void AppendState(System.Text.StringBuilder sb)
        {
            sb.Append('[').Append(Json.Str(Id));
            for (int i = 0; i < Bodies.Length; i++)
            {
                var rb = Bodies[i];
                Vector2 p = rb != null ? rb.position : Vector2.zero;
                float r = rb != null ? rb.rotation : 0f;
                sb.Append(',').Append(p.x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(',').Append(p.y.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(',').Append(r.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
            }
            sb.Append(']');
        }
    }
}
