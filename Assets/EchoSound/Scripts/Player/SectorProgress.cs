using UnityEngine;

namespace EchoSound
{
    /// <summary>Persistent access to deeper expeditions, earned through successful extractions.</summary>
    public static class SectorProgress
    {
        private const string UnlockedKey = "EchoSound_HighestUnlockedSector";
        private const string CompletedKey = "EchoSound_CompletedSectors";
        private const string SelectedKey = "EchoSound_SelectedBunkerLevel";
        public const int SectorCount = 6;
        private const int AllSectorsMask = (1 << SectorCount) - 1;

        public static int HighestUnlocked
        {
            get
            {
                // Older profiles could select any sector. Keep access to the sector they had selected.
                int previousSelection = Mathf.Clamp(PlayerPrefs.GetInt(SelectedKey, 0), 0, SectorCount - 1);
                return Mathf.Clamp(PlayerPrefs.GetInt(UnlockedKey, previousSelection + 1), 1, SectorCount);
            }
        }

        public static bool AllCompleted => (PlayerPrefs.GetInt(CompletedKey, 0) & AllSectorsMask) == AllSectorsMask;

        public static void Initialize()
        {
            if (PlayerPrefs.HasKey(UnlockedKey)) return;
            PlayerPrefs.SetInt(UnlockedKey, HighestUnlocked);
            PlayerPrefs.Save();
        }

        public static bool IsUnlocked(int sector) => sector >= 1 && sector <= HighestUnlocked;

        public static bool IsCompleted(int sector) => sector >= 1 && sector <= SectorCount &&
            (PlayerPrefs.GetInt(CompletedKey, 0) & (1 << (sector - 1))) != 0;

        /// <returns>The newly unlocked sector, or zero if access has not changed.</returns>
        public static int RecordExtraction(int sector)
        {
            if (!IsUnlocked(sector)) return 0;
            int unlocked = HighestUnlocked;
            int completed = PlayerPrefs.GetInt(CompletedKey, 0) | (1 << (sector - 1));
            int next = Mathf.Min(sector + 1, SectorCount);
            PlayerPrefs.SetInt(CompletedKey, completed);
            PlayerPrefs.SetInt(UnlockedKey, Mathf.Max(unlocked, next));
            PlayerPrefs.Save();
            return next > unlocked ? next : 0;
        }
    }
}
