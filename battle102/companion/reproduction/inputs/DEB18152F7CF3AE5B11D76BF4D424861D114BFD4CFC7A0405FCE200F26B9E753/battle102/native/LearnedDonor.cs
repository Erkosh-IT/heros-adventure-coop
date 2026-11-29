using System;
using System.Linq;
using WuLin;

namespace HerosAdventureCoop;

// The side-channel proof and the core volunteer descriptor are sampled from the
// same live donor in the successful Volunteer call, before the next Unity frame.
internal static class LearnedDonor
{
    internal const int SkillId=40202; // Luohan Fist, rank 1
    internal static string LocalProof { get; private set; }
    private static IntPtr localOwner, localSkill;
    private static Guid localEncounter;

    internal static bool IsOwned(GameCharacterInstance c, KungfuInstance k) => c!=null && k!=null &&
        k.TempleteUid==SkillId && k.Level==1 && k.Templete!=null && k.LevelTemplete!=null &&
        k.GameCharacterInstance?.Pointer==c.Pointer;

    internal static KungfuInstance Find(GameCharacterInstance owner)
    {
        var learned=owner?.KungfuInstances;
        if(learned==null || learned.Count!=2)return null;
        for(int i=0;i<learned.Count;i++)if(IsOwned(owner,learned[i]))return learned[i];
        return null;
    }

    internal static void Capture(Guid encounter)
    {
        if(localEncounter==encounter && LocalProof!=null)return;
        LocalProof=null;localOwner=localSkill=IntPtr.Zero;localEncounter=encounter;
        if(encounter==Guid.Empty || !PlayerTeamManager.HasInstance)return;
        var c=PlayerTeamManager.Instance.PlayerDataInstance;
        if(c==null || !c.IsMainCharacter || !RoamingManager.IsRoamingMode)return;
        var k=Find(c);
        if(k==null)return;
        string donor=GuestStarterLoadout.For(c,true), descriptor=GuestCombatDescriptor.For(c);
        if(!GuestStarterLoadout.Valid(donor) || string.IsNullOrEmpty(descriptor))return;
        localOwner=c.Pointer;localSkill=k.Pointer;
        LocalProof=descriptor+";40202/1;"+donor;
    }

    internal static bool StillOwns(Guid encounter)
    {
        var c=PlayerTeamManager.HasInstance ? PlayerTeamManager.Instance.PlayerDataInstance : null;
        return encounter==localEncounter && LocalProof!=null && c?.Pointer==localOwner &&
            c.IsMainCharacter && Find(c)?.Pointer==localSkill;
    }

    internal static string Resolve(string proof,string descriptor)
    {
        if(string.IsNullOrEmpty(proof) || proof.Length>1100 || string.IsNullOrEmpty(descriptor))return null;
        var fields=proof.Split(';');
        return fields.Length==3 && fields[0]==descriptor && fields[1]=="40202/1" &&
            GuestStarterLoadout.Valid(fields[2]) ? fields[2] : null;
    }

    // Only the published effects of this learned skill can differ from the
    // authenticated starter shape. Scaling of derived stats is verified on the
    // detached actor after native construction, including the stamina modifier.
    internal static bool CompatibleFoundation(string foundation,string signed)
    {
        if(!GuestStarterLoadout.TryParse(foundation,out var a) || !GuestStarterLoadout.TryParse(signed,out var b) ||
            a.Stamina!=b.Stamina || a.Force!=b.Force || a.Hp!=b.Hp || a.Ep!=b.Ep || !a.Traits.SequenceEqual(b.Traits))return false;
        foreach(byte key in a.Values.Keys.Union(b.Values.Keys))
        {
            a.Values.TryGetValue(key,out int before);b.Values.TryGetValue(key,out int after);
            int expected=key/32==2 ? GuestStarterLoadout.Keys[key%32] switch {
                "拳掌"=>10000, "攻击"=>100000, "武学常识"=>20000, _=>0
            } : 0;
            if(after!=before && after-before!=expected)return false;
        }
        return true;
    }
}
