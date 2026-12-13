using UnityEngine;

public class ObstacleCollision : MonoBehaviour
{
    private void OnCollisionEnter2D(Collision2D collision)
    {
        // Dark solid obstacle bounce
        if (collision.gameObject.CompareTag("Player"))
        {
            MainAudioManager.Instance?.Play("DarkHit");
        }
    }

    private void OnTriggerEnter2D(Collider2D collision)
    {
        // Bright lethal trigger obstacle
        if (collision.gameObject.CompareTag("Player"))
        {
            MainAudioManager.Instance?.Play("BrightHit");
        }
    }
}
