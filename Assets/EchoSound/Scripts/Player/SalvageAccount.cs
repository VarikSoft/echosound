using UnityEngine;

namespace EchoSound
{
    public static class SalvageAccount
    {
        private const string Key = "EchoSound_ExtractedCredits";
        public static int Balance => PlayerPrefs.GetInt(Key, 0);

        public static bool Owns(string item) => PlayerPrefs.GetInt("EchoSound_Owned_" + item, 0) == 1;

        public static bool TryBuy(string item, int cost)
        {
            int credits = Balance;
            if (string.IsNullOrWhiteSpace(item) || cost <= 0 || credits < cost || Owns(item)) return false;
            PlayerPrefs.SetInt(Key, credits - cost);
            PlayerPrefs.SetInt("EchoSound_Owned_" + item, 1);
            PlayerPrefs.Save();
            return true;
        }

        public static void Deposit(int credits)
        {
            if (credits <= 0) return;
            PlayerPrefs.SetInt(Key, Balance + credits);
            PlayerPrefs.Save();
        }
    }
}
