using UnityEngine;

/// <summary>Small idle movements of map objects: spin, bob, sweep, pulse or travel and start over.</summary>
public sealed class PropMotion : MonoBehaviour
{
    public float Spin;          // degrees per second around the up axis
    public float Bob;           // up and down, metres
    public float Sweep;         // looks left and right by this many degrees
    public float Beat;          // grows and shrinks by this fraction
    public Vector3 Travel;      // moves this far, then starts over
    public float Speed = 0.6f;  // travels per second
    public float Phase;

    private Vector3 home;
    private Vector3 scale;
    private float turned;

    private void Start()
    {
        home = transform.localPosition;
        scale = transform.localScale;
        turned = transform.localEulerAngles.y;
    }

    private void Update()
    {
        Vector3 position = home;
        if (Bob != 0f)
            position += Vector3.up * (Mathf.Sin(Time.time * 2.2f + Phase) * Bob);
        if (Travel != Vector3.zero)
            position += Travel * Mathf.Repeat(Time.time * Speed + Phase, 1f);

        transform.localPosition = position;

        if (Sweep != 0f)
            transform.localRotation = Quaternion.Euler(12f, turned + Mathf.Sin(Time.time * 0.8f + Phase) * Sweep, 0f);
        else if (Spin != 0f)
            transform.Rotate(0f, Spin * Time.deltaTime, 0f);

        if (Beat != 0f)
            transform.localScale = scale * (1f + Beat * Mathf.Abs(Mathf.Sin(Time.time * 3f)));
    }
}
