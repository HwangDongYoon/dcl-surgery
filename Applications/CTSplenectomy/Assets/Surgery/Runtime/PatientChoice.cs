using System;
namespace DCL.Surgery
{
    // Which exterior patient the procedure runs on. Only two exist (user decision 2026-12-12): the golden retriever (issue #125: exported from
    // tools/pharaoh_patient like the Pharaoh, replacing the V59 mesh), the default, and the Pharaoh Hound (issue #178), chosen on the start screen (Request reloads the scene) or with -surgeryPatientPharaoh.
    public static class PatientChoice
    {
        public const string Golden="golden",Pharaoh="pharaoh";
        public static string Requested;
        public static string Current=>Requested??(Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryPatientPharaoh")>=0?Pharaoh:Golden);
        public static bool IsPharaoh=>Current==Pharaoh;
        // Resources folder of the exported exterior (skin, eyes, coat, ties, poses) for the current patient.
        public static string Folder=>IsPharaoh?"PatientVisualsPharaoh/":"PatientVisualsGolden/";
        public static void Request(string patient){Requested=patient;UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);}
    }
}
