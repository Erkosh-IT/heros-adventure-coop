# Dilapidated Temple hidden pickup on TheLastGame/GSE

## Observed in shipped data

- The map and overworld localization keys `MapName_1301` and `WMapName_1301` both resolve to 破庙 / Dilapidated Temple. Its authored interior arrival is (0,4,0). The route table also contains the exit to overworld (100,62) and a separate entrance to secret chamber 1302. [Localized identities](shrine-localization.txt) · [Serialized gateways](../../interaction/research/map-routes.csv)
- The only nonempty building `HiddenItems` list on map 1301 belongs to `Map_1301/Building/xianglu1_2_2`. Its stable gameplay identity is map 1301 and building SaveID 11 at (2,2,0). The serialized GameObject path ID is -2065956305335734141 and its interactive component path ID is -7578050967584690045. The art reference is `Assets/Textures/Map/pomiao/xianglu1.png`. The building uses native GEAR=1 and click type 内含隐藏物品=1 (contains hidden items). Its loaded asset has one item record, ITEM=0, template ID 23204, quantity 2. Cook type is zero. [All interactive buildings in this prefab](shrine-objects.csv) · [Exact stove fields](stove-fields.txt) · [Enums from game metadata](map-enums.txt)
- The item definition pairs integer Uid 23204 with UName 还魂丹. The shipped English string for ItemName_还魂丹 is “Revival pill”. These are paired typed fields in the same serialized item definition, independently linked to the localization table. [Item and localization readback](shrine-localization.txt) · [Odin field decoder](Inspect-ItemNames.ps1)
- The item has Rarity=2. The shipped rarity table sets AbilityExpForPickUp to 150 for rarity 2. Its native metadata field offset is +0x40. The native pickup evaluates the highest rarity in the pack once and passes that value to the team leader's survival/exploration XP property (能力经验_生存_探索). Two pills in that entry produce one nominal +150 XP call. An actual observable XP delta may depend on the current character's progression. [Typed rarity and configured values](pickup-xp.txt) · [Native inventory trace](native-inventory.txt)
- The stove has zero open conditions, empty StoryTag, NPC owner 0, faction -1, and isOwnerPerson false. No story-component script is attached alongside the building and its Transform. The target has one View child containing a sprite renderer. Its 1×1 building anchor itself can block movement. [Authored fields](stove-fields.txt) · [Map reader](Inspect-ShrineMap.ps1)
- Across six scenario node families, the item gain and possession checks inspected contained no item ID 23204. None of 222 ClickBuildingCondition nodes references a tag equal to “11” or belongs to an M1301-prefixed graph. Forty EnterAreaCondition nodes reference 1301 as a whole-map condition. Their presence alone does not show they execute in this save. [Inspection counts](scenario-scan-counts.txt) · [Matching nodes](shrine-scenarios.csv) · [Field scans](Inspect-ShrineScenarios.ps1)

## Derived

The exact reward and map-object identity are suitable for an allowlist. This collectible is a hidden-item search on an incense-burner asset. Native search selection, native bag quantity and the persistence record should each be observed directly. The bag count delta may be measured without using or consuming a pill.

## Unknown from the asset scan

The serialized list describes the initial reward. It cannot show whether a particular save already consumed the search, whether an achievement unlocks for this character, the observed XP change, or whether the mutation survives a normal save and load. Dynamic callbacks, other node families and load-time state remain outside this scan.

## Reproduce by reading game data

From the repository root, use Windows PowerShell 5 with these workspace scripts. They read the local staged game and write their receipts in this research directory.

```powershell
$r = 'local/heros-adventure/mod/pickup/research'
powershell -NoProfile -ExecutionPolicy Bypass -File "$r/Inspect-ShrineMap.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File "$r/Inspect-ItemNames.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File "$r/Inspect-ShrineScenarios.ps1"
```
