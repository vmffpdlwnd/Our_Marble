using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

public class BoardManager : Singleton<BoardManager>
{
    // 게임 씬 전용 매니저입니다. 씬 오브젝트(말, 타일, 보드)를 참조하므로 게임 씬이 로드될 때마다 새로 만들어지게 합니다.
    protected override bool PersistAcrossScenes => false;

    [SerializeField] private BoardController boardController;

    [Tooltip("맵을 못 찾을 때 쓰는 기본 보드. (1맵 DefaultBoardInfo)")]
    [FormerlySerializedAs("boardData")]
    [SerializeField] private BoardData defaultBoard;

    [Tooltip("기본 보드 말고 고를 수 있는 보드. 방의 mapId와 BoardData의 mapId가 같은 것을 쓴다. (2맵 FranchiseBoardInfo)")]
    [SerializeField] private BoardData[] otherBoards;

    [Header("맵별 배경")]
    [Tooltip("게임 씬의 Background. 맵에 맞는 그림으로 바꾼다. 비워 두면 씬의 그림을 그대로 쓴다")]
    [SerializeField] private SpriteRenderer background;

    private BoardData boardData; // 이번 게임에 고른 보드. 처음 쓸 때 SelectBoard로 정한다

    public BoardController BoardController => boardController;
    public BoardData BoardData => boardData != null ? boardData : boardData = SelectBoard();
    
    /// <summary>보드의 전체 칸 수. (BoardData 기준)</summary>
    public int TileCount => BoardData != null ? BoardData.Tiles.Count : 0;
    
    private Dictionary<int, TileData> tilesByIndex;

    // 매 프레임 보는 칸만 따로 모아 둔다. 칸 종류는 게임 중에 바뀌지 않는다 (RebuildLookup에서 채운다)
    private readonly List<TileData> propertyTiles = new List<TileData>();
    private readonly List<TileData> charityTiles = new List<TileData>();

    private void OnEnable() => GameManager.OnPlayerArrived += HandlePlayerArrived;
    private void OnDisable() => GameManager.OnPlayerArrived -= HandlePlayerArrived;

    private void LateUpdate()
    {
        RefreshTollDoubleMarks();
        RefreshCharityAmounts();
    }

    /// <summary>
    /// 통행료 2배 표시를 GameState에 맞춘다. 주인이 2배를 붙인 땅(TollDoubleOwnerId == OwnerId)만 표시한다.
    /// 표시가 바뀌는 곳(카드로 고름, 통행료를 받음, 매각·인수로 주인이 바뀜, 재접속 동기화)이 여러 군데라 하나씩 부르면 빠뜨리기 쉬워서,
    /// 매 프레임 GameState와 맞춘다. 땅은 32칸 이하이고, 바뀐 칸만 다시 그린다. (BoardController.SetTollDoubleMark)
    /// </summary>
    private void RefreshTollDoubleMarks()
    {
        if (boardController == null || tilesByIndex == null) return;
        GameState state = GameManager.Instance != null ? GameManager.Instance.gameState : null;
        if (state == null || state.PropertyStates == null) return;

        // 매 프레임 도는 곳이라 List.Find에 람다를 넘기지 않는다. (땅마다 람다가 새로 만들어져 쓰레기가 쌓이고, 웹에서는 그것을 치울 때 화면이 끊긴다)
        for (int i = 0; i < propertyTiles.Count; i++)
        {
            TileData tile = propertyTiles[i];
            PropertyState property = FindProperty(state.PropertyStates, tile.PropertyId);
            bool marked = property != null && property.OwnerId.HasValue && property.TollDoubleOwnerId == property.OwnerId;
            boardController.SetTollDoubleMark(tile.Index, marked);
        }
    }

    private static PropertyState FindProperty(List<PropertyState> properties, int propertyId)
    {
        for (int i = 0; i < properties.Count; i++)
        {
            if (properties[i].PropertyId == propertyId) return properties[i];
        }
        return null;
    }

    /// <summary>
    /// 기부금 수령 칸에 쌓인 금액(GameState.WelfareFund)을 보여 준다. (v1.3.2)
    /// 금액이 바뀌는 곳(기부금 납부 칸, 벌금 카드, 수리비 카드, 기부금 수령, 재접속 동기화)이 여러 군데라 통행료 2배 표시처럼 매 프레임 맞춘다.
    /// 바뀐 칸만 다시 그린다. (BoardController.SetCharityAmount)
    /// </summary>
    private void RefreshCharityAmounts()
    {
        if (boardController == null || tilesByIndex == null) return;
        GameState state = GameManager.Instance != null ? GameManager.Instance.gameState : null;
        if (state == null) return;

        for (int i = 0; i < charityTiles.Count; i++)
            boardController.SetCharityAmount(charityTiles[i].Index, state.WelfareFund);
    }

    private void HandlePlayerArrived(long playerId, int tileIndex)
    {
        if (boardController == null || tileIndex < 0 || tileIndex >= boardController.BoardTiles.Count) return;
        boardController.BoardTiles[tileIndex]?.PlayAnimation();
    }










    public void RefreshBoard()
    {
        for (int i = 0; i < BoardData.Tiles.Count; i++)
        {
            TileData tileData = tilesByIndex[i];

            if (tileData.Type == TileType.PROPERTY)
            {
                int propertyId = tileData.PropertyId;
                PropertyState propertyState = GameManager.Instance.GetPropertyState(propertyId);
                long? ownerPlayerId = propertyState.OwnerId;

                if (ownerPlayerId == null) continue;

                BuildingLevel buildingLevel = propertyState.BuildingLevel;

                UpdatePropertyTileColor(propertyId, ownerPlayerId);
                UpdatePropertyBuildingVisual(propertyId, buildingLevel);
            }
        }
    }

    public void UpdatePropertyTileColor(int propertyId, long? playerId)
    {
         boardController.UpdatePropertyTileColor(propertyId, playerId);
    }

    public void UpdatePropertyBuildingVisual(int propertyId, BuildingLevel buildingLevel)
    {
        boardController.UpdatePropertyBuildingVisual(propertyId, buildingLevel);
    }




    protected override void OnAwake()
    {
        ChangeToInspectMode();
        
        if(tilesByIndex == null)
            RebuildLookup();
    }

    private void Start()
    {
        boardController.InitializeBoardTiles();
        ApplyBackground();
    }

    /// <summary>맵에 맞는 배경 그림(BoardData)을 넣는다. (v1.4.2 2번) 색과 크기(Tiled)는 씬의 값을 그대로 쓴다.</summary>
    private void ApplyBackground()
    {
        if (background == null || BoardData == null || BoardData.Background == null) return;
        background.sprite = BoardData.Background;
    }

    /// <summary>
    /// 방의 맵 번호(SceneFlow.GameMapId)와 같은 mapId의 보드를 고른다. 못 찾으면 기본 보드.
    /// 호스트, 참가자, 이어하기 모두 게임 시작 알림의 mapId로 게임 씬에 들어오므로 같은 보드가 골라진다.
    /// 방장이 바뀌어도 새 방장은 이미 고른 보드로 이어받는다.
    /// </summary>
    private BoardData SelectBoard()
    {
        int mapId = SceneFlow.GameMapId;
        if (defaultBoard != null && defaultBoard.MapId == mapId) return defaultBoard;

        if (otherBoards != null)
        {
            foreach (BoardData board in otherBoards)
            {
                if (board != null && board.MapId == mapId) return board;
            }
        }

        // 에디터에서 게임 씬을 바로 플레이하면 맵 번호가 0이다
        if (mapId != 0) Debug.LogWarning($"[BoardManager] mapId {mapId}의 보드가 없어 기본 보드를 씁니다.", this);
        return defaultBoard;
    }

    private void RebuildLookup()
    {
        tilesByIndex = new Dictionary<int, TileData>();
        propertyTiles.Clear();
        charityTiles.Clear();
        BoardData boardData = BoardData;

        if (boardData == null)
        {
            Debug.LogError("[BoardManager] BoardData가 연결되지 않았습니다.", this);
            return;
        }
        
        if (boardData.Tiles == null || boardData.Tiles.Count == 0)
        {
            Debug.LogWarning($"[BoardManager] mapId: {boardData.MapId} BoardData.Tiles 초기화 안됨", this);
            return;
        }

        foreach (TileData data in boardData.Tiles)
        {
            if (data == null)
            {
                Debug.LogWarning($"[BoardManager] mapId: {boardData.MapId} BoardData.Tiles 원소 중 null값 존재", this);
                continue;
            }

            if (!tilesByIndex.TryAdd(data.Index, data))
            {
                Debug.LogWarning($"[BoardManager] mapId: {boardData.MapId} BoardData.Tiles 에서 TileData.index 중복: {data.Index})", this);
                continue;
            }

            if (data.Type == TileType.PROPERTY) propertyTiles.Add(data);
            else if (data.Type == TileType.CHARITY) charityTiles.Add(data);
        }
    }
    
    public TileData GetTileData(int index)
    {
        if (tilesByIndex == null)
        {
            RebuildLookup();
        }

        return tilesByIndex.TryGetValue(index, out TileData data)?  data : null;
    }
    
    
    
    // 타일 선택 기능과 관련된 BoardController측 함수 호출
    
    public void ChangeToSelectTravelMode()
    {
        boardController.ChangeToSelectTravelMode();
    }

    public void ChangeToSelectSellMode()
    {
        boardController.ChangeToSelectSellMode();
    }

    public void ChangeToInspectMode()
    {
        boardController.ChangeToInspectMode();
    }
}