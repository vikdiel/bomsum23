using System;
using System.Collections;
using System.Threading;
using UnityEditor;
using UnityEngine;

namespace StoryCycling.WorldGen.Editor
{
    // Führt die gemeinsamen Abruf-Coroutinen (Runtime/WorldGen/Fetch) im Editor blockierend aus,
    // damit Editor-Menü und Gerät denselben Code laufen lassen. Fehler (done != null) werden als Ausnahme gemeldet.
    public static class EditorFetchRunner
    {
        public delegate IEnumerator FetchRoutine(Action<float, string> progress, Action<string> done);

        public static void Run(string title, FetchRoutine routine)
        {
            string error = null; bool finished = false;
            try
            {
                Drive(routine((t, what) => EditorUtility.DisplayProgressBar(title, what, t),
                              e => { error = e; finished = true; }));
            }
            finally { EditorUtility.ClearProgressBar(); }
            if (!finished) throw new InvalidOperationException(title + ": Fetch completed without a result.");
            if (error != null) throw new InvalidOperationException(title + ": " + error);
        }

        private static void Drive(IEnumerator routine)
        {
            while (routine.MoveNext())
            {
                object current = routine.Current;
                if (current is AsyncOperation op) { while (!op.isDone) Thread.Sleep(20); }
                else if (current is IEnumerator nested) Drive(nested);
            }
        }
    }
}
