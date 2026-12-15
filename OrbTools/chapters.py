"""Local episode lookup for Orbitals 1.0.5. No profile or network access."""

from pathlib import Path
from stat import S_ISREG


# DA_ChapterSelect_MainStoryLine order and ru-RU/Game.locres ST_UI_FrontEnd.
# The separate postgame episode uses ST_UI_GenericPrompts.NG_MinigameTitle.
TITLES = {
    1: "Поселение",
    2: "Астероидные поля",
    3: "Зона добычи глубинной материи",
    4: "Станция переработки с кристаллами",
    5: "Ядро астероида из глубинной материи",
    6: "Мёрзлые глубины",
    7: "Битва с дронотранспортёром",
    8: "Кладбище кораблей",
    9: "Кузня",
    10: "Тайные сады",
    11: "Битва с Машиной Единодушия",
    12: "Тусовка",
}

# Short, spoiler-free summaries for presence. These describe the episode as a whole.
GOALS = {
    1: "Подготовиться к полёту",
    2: "Провести корабль сквозь астероиды",
    3: "Попасть в ритм",
    4: "Совместить цветные лучи",
    5: "Преодолеть перепады гравитации",
    6: "Спуститься под лёд",
    7: "Отбить атаку дронов",
    8: "Пролететь среди обломков",
    9: "Пробраться через Кузню",
    10: "Исследовать сады вдвоём",
    11: "Выстоять в бою",
    12: "Сыграть в мини-игры",
}

# Exact non-development names in DA_Checkpoints_*. Unknown names stay private.
CHECKPOINTS = {
    "SettlementExterior_Intro": 1,
    "SettlementExterior_Intro_PostCutscene02": 1,
    "SettlementExterior_PostDMC": 1,
    "SettlementExterior_PostFactory": 1,
    "SettlementExterior_PostFactoryReturn": 1,
    "SettlementExterior_PostFrozenDepths": 1,
    "SettlementExterior_PostSecretGarden": 1,
    "SettlementInterior_Intro": 1,
    "SettlementInterior_IntroCutscene": 1,
    "SettlementInterior_Intro_AfterFiresPutOut": 1,
    "SettlementInterior_PostDMC": 1,
    "SettlementInterior_PostFactory": 1,
    "SettlementInterior_PostFrozenDepths": 1,
    "SettlementInterior_PostParty": 1,
    "Asteroid Fields - From Push Hulk": 2,
    "AsteroidFields - CompleteColourAndMusic": 2,
    "AsteroidFields - DMC": 2,
    "AsteroidFields - DMCAfterMerchant": 2,
    "AsteroidFields - DMCDoorFirstTime": 2,
    "AsteroidFields - EnteredDMC": 2,
    "AsteroidFields - FirstArrival": 2,
    "AsteroidFields - From Pump Hulk": 2,
    "AsteroidFields - FromColourHulk": 2,
    "AsteroidFields - FromMusicHulk": 2,
    "AsteroidFields - Merchant Completed": 2,
    "AsteroidFields - Merchant Entrance": 2,
    "AsteroidFields - MerchantPostEntrance": 2,
    "AsteroidFields - PushHulkEntrance": 2,
    "AsteroidFields - RoadToDMC": 2,
    "AsteroidFields - Second Arrival": 2,
    "CheckPoint_MusicHulk": 3,
    "ColourHulk_CompleteBlueArea": 4,
    "ColourHulk_CompleteGreenArea": 4,
    "ColourHulk_CompleteRedArea": 4,
    "ColourHulk_Entrance": 4,
    "GravityHulk_2D": 5,
    "GravityHulk_2D_End": 5,
    "GravityHulk_Entrance": 5,
    "GravityHulk_HoverBoardEnd": 5,
    "GravityHulk_HoverBoardStart": 5,
    "PumpHulk_Entrance": 6,
    "PumpHulk_PostElevator": 6,
    "PumpHulk_PostGolfRooms": 6,
    "PumpHulk_PostJetpack": 6,
    "PumpHulk_PostLava": 6,
    "Checkpoint_CargoShip_Entrance": 7,
    "Checkpoint_CargoShip_EvilEye": 7,
    "Checkpoint_CargoShip_Freeze": 7,
    "Checkpoint_CargoShip_Obstacle": 7,
    "Checkpoint_CargoShip_Pool": 7,
    "Checkpoint_CargoShip_TopDown": 7,
    "Checkpoint_ShipGraveyard_FromJaga": 8,
    "Checkpoint_ShipGraveyard_FromSettlement": 8,
    "Checkpoint_ShipGraveyard_SecondArrival": 8,
    "ShipGraveyard_FromFactory": 8,
    "FacTower_LavaEscape_Start": 9,
    "FacTower_PistonDoor": 9,
    "FactoryTrench_Entrance": 9,
    "FactoryTrench_FanPuzzle": 9,
    "FactoryTrench_MineCart": 9,
    "FactoryTrench_MineCart_SavePoint": 9,
    "FactoryTrench_PostElevator": 9,
    "FactoryTrench_ReactorTube": 9,
    "Tower_Entrance": 9,
    "Tower_LavaChase_Start": 9,
    "Tower_PostOrthoTower": 9,
    "SecretGarden_Entrance": 10,
    "SecretGarden_Hub": 10,
    "SecretGarden_Mole": 10,
    "TogenBossFight_IntroCutscene": 11,
    "TogenBossFight_Part1_TogenChase": 11,
    "TogenBossFight_Part1_TogenChase_ForkApproach": 11,
    "TogenBossFight_Part1_TogenChase_OMMSwap": 11,
    "TogenBossFight_Part1_TogenChase_OMMSwapPostFork": 11,
    "TogenBossFight_Part1_TogenChase_PowerCouplingCinematic": 11,
    "TogenBossFight_Part1_TransitionToPowerCoupling": 11,
    "TogenBossFight_Part2_PowerCoupling": 11,
    "TogenBossFight_Part2_TogenTransformCutscene": 11,
    "TogenBossFight_Part3_Arena_Intro": 11,
    "TogenBossFight_Part3_BeamStruggle": 11,
    "TogenBossFight_Part3_BulletHell": 11,
    "TogenBossFight_Part3_Dark": 11,
    "TogenBossFight_Part3_ThunderMissile": 11,
    "TogenBossFight_Part3_WhiteRoom": 11,
    "TogenBossFight_ShipInteriorStart": 11,
    "TogenBossFight_TogenDefeatedCutscene": 11,
    "Ship_Hangout": 12,
}

_LIMIT = 1024 * 1024
_SAVE_CLASS = "/Game/Orbitals/SaveData/BP_OrbSaveGame.BP_OrbSaveGame_C"
_KEYS = ("LastCheckpointName", "LastMainCheckpointName")
_BY_NAME = {name.casefold(): chapter for name, chapter in CHECKPOINTS.items()}


def _parse(raw: bytes) -> int:
    """Parse the outer property tags, ignoring the contents of unrelated values."""
    pos = 0

    def take(size):
        nonlocal pos
        if size > len(raw) - pos:
            raise ValueError("truncated GVAS")
        pos += size
        return raw[pos - size:pos]

    def u32():
        return int.from_bytes(take(4), "little")

    def name():
        size = u32()
        if not 1 < size <= 2048:
            raise ValueError("invalid name size")
        data = take(size)
        if data[-1] or b"\0" in data[:-1]:
            raise ValueError("invalid name")
        return data[:-1].decode("ascii")

    def property_type(depth=0):
        kind, count = name(), u32()
        if depth >= 16 or count > 32:
            raise ValueError("invalid property type")
        for _ in range(count):
            property_type(depth + 1)
        return kind, count

    if take(4) != b"GVAS" or u32() != 3:
        return 0
    take(18)  # Package versions, engine version and changelist.
    if name() != "++Orbitals_Mainline+Day30" or u32() != 3:
        return 0
    take(u32() * 20)  # Custom versions, each a GUID and an int32.
    if name() != _SAVE_CLASS or take(1) != b"\0":
        return 0

    seen = set()
    values = {}
    while True:
        key = name()
        if key == "None":
            break
        if key in seen:
            return 0
        seen.add(key)
        kind, count = property_type()
        size, flags = u32(), take(1)[0]
        if flags not in (0, 8, 16, 24):
            return 0
        if key in _KEYS:
            if kind != "NameProperty" or count or flags:
                return 0
            end = pos + size
            values[key] = _BY_NAME.get(name().casefold(), 0)
            if pos != end:
                return 0
        else:
            take(size)
    # Check the trailer before publishing any result, including a known first field.
    if u32() or pos != len(raw):
        return 0
    return values.get(_KEYS[0], 0) or values.get(_KEYS[1], 0)


def read_chapter(path: str | Path) -> int:
    """Return the episode at the last saved checkpoint, or 0 if unavailable."""
    try:
        path = Path(path)
        info = path.stat()
        if not S_ISREG(info.st_mode) or not 0 < info.st_size <= _LIMIT:
            return 0
        with path.open("rb") as stream:
            data = stream.read(info.st_size + 1)
        if len(data) != info.st_size:
            return 0
        return _parse(data)
    except (OSError, ValueError, TypeError):
        return 0
