using System;
using System.Collections.Generic;
using Newtonsoft.Json;

/// <summary>업적을 올리는 일. 업적마다 어떤 일이 몇 번 일어나면 달성인지를 정할 때 쓴다.</summary>
public enum AchievementEvent
{
    GameFinished, // 한 판을 끝까지 했다 (이겨도 져도 센다)
    GameWon,      // 한 판을 이겼다
}

/// <summary>업적 하나의 정의. 이름, 설명, 올리는 일, 목표 횟수.</summary>
public sealed class AchievementDef
{
    /// <summary>저장하는 이름. 한 번 정하면 바꾸지 않는다 (바꾸면 모아 둔 진행도가 사라진 것처럼 보인다)</summary>
    public readonly string Id;

    /// <summary>화면에 보이는 이름과 설명(한국어). 보여 줄 때 Loc.T로 번역한다</summary>
    public readonly string Name;
    public readonly string Description;

    public readonly AchievementEvent Event;

    /// <summary>이 횟수만큼 일어나면 달성</summary>
    public readonly int Target;

    public AchievementDef(string id, string name, string description, AchievementEvent achievementEvent, int target)
    {
        Id = id;
        Name = name;
        Description = description;
        Event = achievementEvent;
        Target = Math.Max(1, target);
    }
}

/// <summary>
/// 업적 베이스 (v1.4.1 8번, 기획서 "업적 (계획)"). 업적 목록과 진행도 계산, 저장하는 글(JSON)을 다룬다.
/// 진행도는 PlayFab 플레이어 데이터의 키 하나(Achievements)에 { "업적 이름": 횟수 } 모양으로 담는다. 읽고 쓰는 일은 AchievementService가 한다.
/// Unity 기능을 쓰지 않는 클래스다.
///
/// 업적을 더하려면 All에 한 줄을 더한다. 올리는 일(AchievementEvent)이 새로 필요하면 enum에 더하고 올리는 곳에서 부른다.
/// 이미 저장된 업적의 Id와 Target을 바꾸지 않는다. 목록에서 뺀 업적의 진행도도 지우지 않고 그대로 둔다.
/// 지금 목록은 시험용이다. 실제 업적 구성과 목록 화면은 v1.4.2에서 한다.
/// </summary>
public static class AchievementRules
{
    /// <summary>진행도를 저장하는 PlayFab 계정 데이터 키</summary>
    public const string UserDataKey = "Achievements";

    public static readonly AchievementDef[] All =
    {
        new AchievementDef("first_game", "첫 판 끝내기", "게임을 한 판 끝까지 해요", AchievementEvent.GameFinished, 1),
        new AchievementDef("first_win", "첫 승리", "게임에서 이겨요", AchievementEvent.GameWon, 1),
        new AchievementDef("five_games", "다섯 판 끝내기", "게임을 다섯 판 끝까지 해요", AchievementEvent.GameFinished, 5),
    };

    public static AchievementDef Find(string id)
    {
        foreach (AchievementDef def in All)
            if (def.Id == id) return def;
        return null;
    }

    /// <summary>
    /// 저장된 글을 읽는다. 아직 저장한 적이 없으면(빈 글) 빈 진행도로 true.
    /// 글이 깨졌으면 false다. 이때는 호출한 쪽이 빈 진행도로 덮어쓰지 않아야 한다. (깨진 것을 빈 값으로 저장하면 모아 둔 진행도가 사라진다)
    /// 음수는 0으로 맞춘다.
    /// </summary>
    public static bool TryParse(string json, out Dictionary<string, int> progress)
    {
        progress = new Dictionary<string, int>();
        if (string.IsNullOrWhiteSpace(json)) return true;

        try
        {
            var parsed = JsonConvert.DeserializeObject<Dictionary<string, int>>(json);
            if (parsed == null) return false;
            foreach (KeyValuePair<string, int> pair in parsed)
                progress[pair.Key] = Math.Max(0, pair.Value);
            return true;
        }
        catch (JsonException)
        {
            progress = new Dictionary<string, int>();
            return false;
        }
    }

    /// <summary>저장할 글을 만든다. 목록에 없는 업적의 진행도도 그대로 담는다.</summary>
    public static string Serialize(Dictionary<string, int> progress)
    {
        return JsonConvert.SerializeObject(progress);
    }

    /// <summary>이 업적의 진행도. 목표보다 크게 세지 않는다.</summary>
    public static int ProgressOf(Dictionary<string, int> progress, AchievementDef def)
    {
        progress.TryGetValue(def.Id, out int value);
        return Math.Min(Math.Max(0, value), def.Target);
    }

    public static bool IsUnlocked(Dictionary<string, int> progress, AchievementDef def)
    {
        return ProgressOf(progress, def) >= def.Target;
    }

    /// <summary>
    /// 한 판이 끝났을 때 진행도를 올린다. 끝까지 한 판으로 세고, 이겼으면 승리도 센다.
    /// 이미 달성한 업적은 더 세지 않는다. 이번에 처음 달성한 업적을 돌려준다.
    /// </summary>
    public static List<AchievementDef> ApplyGame(Dictionary<string, int> progress, bool won)
    {
        var unlocked = new List<AchievementDef>();
        Apply(progress, AchievementEvent.GameFinished, unlocked);
        if (won) Apply(progress, AchievementEvent.GameWon, unlocked);
        return unlocked;
    }

    private static void Apply(Dictionary<string, int> progress, AchievementEvent achievementEvent, List<AchievementDef> unlocked)
    {
        foreach (AchievementDef def in All)
        {
            if (def.Event != achievementEvent) continue;
            if (IsUnlocked(progress, def)) continue;

            progress.TryGetValue(def.Id, out int before);
            progress[def.Id] = Math.Max(0, before) + 1;
            if (IsUnlocked(progress, def)) unlocked.Add(def);
        }
    }
}