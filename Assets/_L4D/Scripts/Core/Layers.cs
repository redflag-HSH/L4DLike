namespace L4D
{
    // 빌더(L4DSceneBuilder)가 TagManager 에 같은 이름으로 등록한다.
    public static class Layers
    {
        public const int Default = 0;
        public const int Survivor = 8;
        public const int Infected = 9;
        public const int Debris = 10;       // 시체/파편: 캐릭터와 충돌하지 않음
        public const int Interactable = 11; // 아이템/상호작용 트리거

        public const int EnvironmentMask = 1 << Default;
        public const int CharacterMask = (1 << Survivor) | (1 << Infected);
        public const int ShootMask = EnvironmentMask | CharacterMask;
        public const int SightMask = EnvironmentMask;
    }
}
