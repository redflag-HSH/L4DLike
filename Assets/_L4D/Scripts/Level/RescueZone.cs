namespace L4D
{
    // 피날레 탑승 구역: 구조 차량이 도착한 뒤, 서 있는 생존자 전원이 안에 들어오면 탈출 (다운된 생존자는 남겨진다)
    public class RescueZone : SurvivorZone
    {
        public FinaleController finale;

        protected override void Check()
        {
            if (finale == null || !finale.RescueArrived) return;
            int standing = 0;
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive || s.IsIncapacitated) continue;
                standing++;
                if (!Contains(s)) return;
            }
            if (standing > 0) finale.Escape();
        }
    }
}
