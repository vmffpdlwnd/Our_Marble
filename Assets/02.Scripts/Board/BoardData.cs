using System;
using System.Collections.Generic;
using UnityEngine;

public enum TileType // TileData 와 매칭되게 TileType으로 수정했습니다. 타일데이터 명이 BoardTileData 였다면 타입 명도 BoardTileType으로 유지했을것입니다. <- 김건욱
{
    START,
    PROPERTY,
    GOLDEN_KEY,
    ISLAND,         // 무인도
    DONATION,       // 기부금 납부
    CHARITY,        // 기부금 수령
    WORLD_TRAVEL    // 자유여행
}

[Serializable]
public class TileData
{
    [SerializeField, Min(0)] private int index;
    [SerializeField] private TileType type;
    [Tooltip("PROPERTY 타입에서만 사용합니다.")]
    [SerializeField] private int propertyId;

    public int Index => index;
    public TileType Type => type;
    public int PropertyId => propertyId;
}

[CreateAssetMenu(fileName = "NewBoardData", menuName = "Board/BoardData")]
public class BoardData : ScriptableObject
{
    [SerializeField, Min(1)] private int mapId = 1;
    [SerializeField] private List<TileData> tiles = new();

    [Header("맵별 그림 (비워 두면 원래 그림을 그대로 쓴다)")]
    [SerializeField] private Sprite background;
    [SerializeField] private Sprite islandImage;
    [SerializeField] private Sprite atmImage;
    [SerializeField] private Sprite planeImage;
    [SerializeField] private Sprite cloud0Image;
    [SerializeField] private Sprite cloud1Image;
    [Tooltip("무인도 칸 그림을 옮기는 거리 (오른쪽 +, 위쪽 +)")]
    [SerializeField] private Vector2 islandOffset;
    [Tooltip("세계여행 칸 그림을 옮기는 거리 (오른쪽 +, 위쪽 +)")]
    [SerializeField] private Vector2 worldTravelOffset;
    [Tooltip("황금열쇠 카드 그림. 칸 번호 = 카드 id")]
    [SerializeField] private Sprite[] cardImages;

    public int MapId => mapId;
    public IReadOnlyList<TileData> Tiles => tiles;

    public Sprite Background => background;
    public Sprite IslandImage => islandImage;
    public Sprite AtmImage => atmImage;
    public Sprite PlaneImage => planeImage;
    public Sprite Cloud0Image => cloud0Image;
    public Sprite Cloud1Image => cloud1Image;
    public Vector2 IslandOffset => islandOffset;
    public Vector2 WorldTravelOffset => worldTravelOffset;

    /// <summary>이 맵에서 쓰는 황금열쇠 카드 그림. 없으면 null (카드 에셋의 그림을 쓴다)</summary>
    public Sprite CardImageOf(int cardId) =>
        cardImages != null && cardId >= 0 && cardId < cardImages.Length ? cardImages[cardId] : null;
}