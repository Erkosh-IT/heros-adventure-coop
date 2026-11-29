# Names actually observed in both generated TheLastGame 5006 QA slots.
$SlotMembers=@(
    'SaveObjectAchievement.save','SaveObjectAuction.save','SaveObjectBountyHunter.save',
    'SaveObjectDynamicData.save','SaveObjectFaction.save','SaveObjectGame.save',
    'SaveObjectGameCharacter.save','SaveObjectGameTime.save','SaveObjectMapManager.save',
    'SaveObjectNews.save','SaveObjectPagoda.save','SaveObjectPlayerTeam.save',
    'SaveObjectSchedulData.save','SaveObjectStory.save','SaveObjectTouristData.save'
)
function GetSlotMembers([string]$path){
    $items=@(Get-ChildItem -LiteralPath $path -Force)
    $expected=$SlotMembers
    if('SaveObjectRandomBattle.save' -cin $items.Name){$expected+= 'SaveObjectRandomBattle.save'}
    if($items.Count -ne $expected.Count -or @(Compare-Object -ReferenceObject $expected -DifferenceObject $items.Name).Count -or
        @($items|Where-Object {$_.PSIsContainer -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $_.Length -gt 1MB}).Count){throw 'Unexpected QA slot contents'}
    return $items
}
