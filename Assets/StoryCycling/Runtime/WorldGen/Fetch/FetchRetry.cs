using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace StoryCycling.WorldGen
{
    // Wiederholung für Netzabrufe (DEM-Kacheln, Overpass, WorldCover) mit wachsender Pause — z. B. iPad "Curl error 92 HTTP/2 stream reset".
    public static class FetchRetry
    {
        public const int Attempts = 5;
        public static readonly float[] DelaysSeconds = { 1f, 3f, 8f, 15f };   // Pause nach Fehlversuch 1, 2, 3, 4

        // Pause nach dem Fehlversuch Nr. failed (1-basiert).
        public static float DelayAfter(int failed) => DelaysSeconds[Mathf.Clamp(failed - 1, 0, DelaysSeconds.Length - 1)];

        public sealed class Response { public byte[] Data; public string Text; public string Error; public long Code; public int Tries; }

        // Coroutine, wirft nie. Bis zu attempts Versuche; create() liefert je Versuch eine neue Anfrage.
        // Erfolg: Data/Text gesetzt, Error null. Sonst Error = letzter req.error.
        public static IEnumerator Send(Func<UnityWebRequest> create, int timeoutSeconds, int attempts, string label, Response result)
        {
            if (attempts < 1) attempts = 1;
            for (int n = 1; n <= attempts; n++)
            {
                bool ok;
                using (UnityWebRequest req = create())
                {
                    req.timeout = timeoutSeconds;
                    yield return req.SendWebRequest();
                    result.Tries = n;
                    result.Code = req.responseCode;
                    ok = req.result == UnityWebRequest.Result.Success;
                    if (ok) { result.Data = req.downloadHandler.data; result.Text = req.downloadHandler.text; result.Error = null; }
                    else { result.Data = null; result.Text = null; result.Error = req.error; }
                }
                if (ok) yield break;
                if (n < attempts)
                {
                    Debug.LogWarning($"{label}: Attempt {n}/{attempts} failed ({result.Error}), retrying in {DelayAfter(n)} s.");
                    yield return new WaitForSecondsRealtime(DelayAfter(n));
                }
            }
        }
    }
}
