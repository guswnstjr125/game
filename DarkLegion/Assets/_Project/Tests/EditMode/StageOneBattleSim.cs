using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// 1단계 카드 포함 전투 시뮬 (#76 1-3, `32` BAL-04 사전 확인, `01` D-14·D-29).
    /// 실제 export JSON(`DarkLegion/DesignData`)으로 Encounters 1~2층 편성을 만들고, NEC 시작 덱(`18` §2)을 <see cref="SimBot"/>이 플레이한다.
    /// 전투마다 HP 80에서 시작해 독립으로 잰다 (보상 카드·휴식·이전 전투 손실 없음). 수동 플레이(BAL-04)를 대신하지 않는다.
    /// </summary>
    public static class StageOneBattleSim
    {
        /// <summary>`18` §2 NEC 시작 덱 10장.</summary>
        public static readonly string[] NecStartDeck =
        {
            "NEC_MON_001", "NEC_MON_002", "NEC_MON_003", "NEC_MON_004", "NEC_SKL_001",
            "NEC_SKL_003", "NEC_ACT_001", "NEU_MON_001", "NEU_MON_003", "NEU_ACT_001"
        };

        public const int StartHp = 80;
        /// <summary>피의 잔 `REL_BLOOD_CHALICE`: 턴의 첫 희생 Crystal +1 (D-04·D-06).</summary>
        public const int BloodChaliceBonus = 1;

        public sealed class Result
        {
            public Encounter Encounter;
            public bool Wave2;
            public int Seed;
            public BattleOutcome Outcome;
            public int Turns;
            public int HpLoss;
            /// <summary>시뮬레이터 전달 분류. 비상 중단은 <c>simulation_error</c>이며 정상 패배 집계에 넣지 않는다 (IMP-006).</summary>
            public string Classification => BattleOutcomeClassification.ForSimulation(Outcome);
        }

        private static GameData _data;
        private static GameDataLoadResult _loaded;

        public static GameData Data()
        {
            if (_data != null) return _data;
            string dir = DesignDataParityTests.FindDesignData();
            if (dir == null) throw new FileNotFoundException("DarkLegion/DesignData/*.json 없음 — python tools/export_game_data.py");
            var texts = Directory.GetFiles(dir, "*.json").ToDictionary(f => Path.GetFileNameWithoutExtension(f), f => File.ReadAllText(f));
            return _data = GameData.FromJson(texts);
        }

        public static GameDataLoadResult Loaded() => _loaded ?? (_loaded = GameDataLoader.Load(Data()));

        /// <summary>`06` Encounters의 그 층 편성 (Core 로더, D-61).</summary>
        public static List<Encounter> Encounters(int floor) => Loaded().Encounters.All.Where(e => e.Floor == floor).ToList();

        public static BattleContext Build(Encounter enc, bool wave2, int seed)
        {
            var loaded = Loaded();
            var ctx = new BattleContext(seed)
            {
                Cards = loaded.Cards,
                EnemyKits = loaded.EnemyKits,
                BossPatterns = loaded.BossPatterns,
                Fusion = loaded.Fusion
                // 피의 잔 턴 첫 희생 Crystal(BloodChaliceBonus)은 RD08-D06으로 제거 (IMP-024A). 유물 재설계는 RD-17.
            };
            int id = 0;
            var deck = NecStartDeck.Select(c => ctx.Cards.Get(c).CreateCard(++id, false)).ToList();
            ctx.Player = new RuntimePlayer("P", StartHp, new RuntimeDeck(deck, ctx.Random));

            EncounterFactory.Spawn(ctx, enc, wave2, enc.Node - 1);
            return ctx;
        }

        public static Result Run(Encounter enc, bool wave2, int seed)
        {
            var ctx = Build(enc, wave2, seed);
            var bot = new SimBot();
            while (ctx.Outcome == BattleOutcome.None && ctx.Turn < BattleLimits.MaxTurnCount)
            {
                ctx.StartPlayerTurn();
                if (ctx.Queue.EmergencyStopped) { ctx.EvaluateOutcome(); break; }
                bot.PlayMainPhase(ctx);
                if (ctx.Queue.EmergencyStopped) { ctx.EvaluateOutcome(); break; }
                ctx.EndPlayerTurn();
            }
            return new Result
            {
                Encounter = enc,
                Wave2 = wave2,
                Seed = seed,
                Outcome = ctx.Outcome,
                Turns = ctx.Turn,
                HpLoss = StartHp - System.Math.Max(0, ctx.Player.CurrentHP)
            };
        }
    }
}
