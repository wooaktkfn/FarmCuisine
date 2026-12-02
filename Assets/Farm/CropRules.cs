using System;

namespace FarmCuisine
{
    [Serializable] public sealed class CropRules
    {
        public int initial, cap;
        public float baseHP;
        public float arenaDepth=3.55f,shieldMultiplier=.5f,chargeMultiplier=1.4f,
                     pierceMultiplier=.5f,burnSeconds=3f,burnDps=2f;
        public float bossRearRange=6.4f,bossRearRadius=1.38f,bossRearWindup=1.28f,bossRearDamage=29f;
        public int wardCost=24, matureReplacementCreditPercent=45, matureReplacementMinCost=12;
        public int saleRefundPercent=40;
        public float wardCooldown=24, wardDuration=3.6f, wardReduction=.48f, wardRadius=2.08f;
        public CropType[] crops;
        public EnemyType[] enemies;
        public CropWave[] waves;
    }
    [Serializable] public sealed class CropType
    {
        public string name, role, attack;
        public float speed, range, radius, projectile, splash, windup;
        public int[] cost;
        public CropTier[] stages;
    }
    [Serializable] public sealed class CropTier
    {
        public float hp, damage, attackSeconds, produceSeconds;
    }
    [Serializable] public sealed class EnemyType
    {
        public string name;
        public float hp, damage, attackSeconds, speed, range, radius, windup, splash, armor;
        public int reward;
    }
    [Serializable] public sealed class CropWave
    {
        public float at;
        public string name;
        public CropGroup[] groups;
    }
    [Serializable] public sealed class CropGroup
    {
        public int enemy, count;
        public float offset, interval, attackScale, splashRadius;
    }
}
