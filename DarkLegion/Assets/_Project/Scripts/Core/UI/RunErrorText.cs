namespace DarkLegion.Core
{
    /// <summary>POP-01에 보일 문장 (RD-20 §11). 무엇이 실패했는지와 파일이 그대로라는 점만 알린다.</summary>
    public static class RunErrorText
    {
        public static string Title(RunError error)
        {
            switch (error.Kind)
            {
                case RunErrorKind.SaveFailed: return "저장하지 못했습니다";
                case RunErrorKind.SettlementFailed: return "정산을 마치지 못했습니다";
                case RunErrorKind.EmergencyStopped: return "전투를 안전하게 멈췄습니다";
                case RunErrorKind.NodeUnavailable: return "이 칸을 열 수 없습니다";
                case RunErrorKind.CatalogUnreadable: return "게임 데이터를 읽을 수 없습니다";
                case RunErrorKind.ProfileUnreadable: return "프로필을 읽을 수 없습니다";
                default: return "이 런을 이어 할 수 없습니다";
            }
        }

        public static string Body(RunError error)
        {
            string text = Reason(error);
            if (error.FailedRetries > 0) text += "\n재시도 " + error.FailedRetries + "회 실패";
            return text + "\n오류 코드: " + error.Code;
        }

        static string Reason(RunError error)
        {
            switch (error.Kind)
            {
                case RunErrorKind.SaveFailed:
                    return Point(error.Point) + " 저장에 실패했습니다. 패배가 아니며 마지막으로 저장한 파일은 그대로 있습니다."
                        + (error.CanReturnToTitle ? "" : "\n확정한 결과를 지키기 위해 저장이 끝날 때까지 나갈 수 없습니다.");
                case RunErrorKind.SettlementFailed:
                    return "런 결과는 저장돼 있습니다. 다시 시도해도 기록은 한 번만 반영됩니다.";
                case RunErrorKind.PreviousVersion:
                    return "이전 버전에서 저장한 런입니다. 이 버전에서는 이어 할 수 없으며 파일은 그대로 보관됩니다.";
                case RunErrorKind.ContentChanged:
                    return "게임 데이터가 바뀌어 이 런을 이어 할 수 없습니다. 파일은 그대로 보관됩니다.";
                case RunErrorKind.UnsupportedVersion:
                    return "이 버전이 지원하지 않는 저장입니다. 파일은 그대로 보관됩니다.";
                case RunErrorKind.DefinitionMismatch:
                    return "저장에 있는 카드나 유물을 게임 데이터에서 찾을 수 없습니다. 파일은 그대로 보관됩니다.";
                case RunErrorKind.SaveDamaged:
                    return "저장 파일이 손상됐습니다. 파일은 그대로 보관됩니다.";
                case RunErrorKind.SettlementConflict:
                    return "저장된 런과 프로필의 정산 기록이 맞지 않습니다. 두 파일은 그대로 보관됩니다.";
                case RunErrorKind.ProfileUnreadable:
                    return "프로필 파일을 읽을 수 없습니다. 새 파일로 덮어쓰지 않고 그대로 보관합니다.";
                case RunErrorKind.EmergencyStopped:
                    return "오류가 생겨 전투를 멈췄습니다. 패배가 아니며 전투 시작 지점의 저장은 그대로 있습니다.";
                case RunErrorKind.NodeUnavailable:
                    return "게임 데이터가 맞지 않습니다. 이 칸은 완료되지 않았고 저장도 바뀌지 않았습니다.";
                default:
                    return "설치된 게임 데이터 파일을 확인해 주세요. 저장 파일은 건드리지 않았습니다.";
            }
        }

        static string Point(RunSavePoint? point)
        {
            switch (point)
            {
                case RunSavePoint.StartRun: return "새 런";
                case RunSavePoint.EnterNode: return "노드 진입";
                case RunSavePoint.VictoryReward: return "승리 보상";
                case RunSavePoint.ConfirmEffect: return "선택 결과";
                case RunSavePoint.CompleteNode: return "노드 완료";
                case RunSavePoint.EndRun: return "런 종료";
                default: return "진행 상태";
            }
        }
    }
}
