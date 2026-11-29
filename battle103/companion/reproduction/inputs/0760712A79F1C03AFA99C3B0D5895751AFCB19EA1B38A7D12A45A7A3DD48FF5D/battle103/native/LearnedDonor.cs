using System;
using System.Security.Cryptography;
using System.Text;
using WuLin;

namespace HerosAdventureCoop;

// The side-channel proof and the core volunteer descriptor are sampled from the
// same live donor in the successful Volunteer call, before the next Unity frame.
internal static class LearnedDonor
{
    internal const int SkillId=40202; // Luohan Fist, rank 1
    internal static string LocalProof { get; private set; }
    internal const int StarterId=40201;
    private static IntPtr localOwner, localSkill, localStarter;
    private static Guid localEncounter;

    internal static bool IsOwned(GameCharacterInstance c, KungfuInstance k,int id=SkillId) => c!=null && k!=null &&
        (id==StarterId || id==SkillId) && k.TempleteUid==id && k.Level==1 && k.Templete!=null && k.LevelTemplete!=null &&
        k.GameCharacterInstance?.Pointer==c.Pointer;

    internal static KungfuInstance Find(GameCharacterInstance owner,int id=SkillId)
    {
        var learned=owner?.KungfuInstances;
        if(learned==null || learned.Count!=2)return null;
        KungfuInstance found=null;
        for(int i=0;i<learned.Count;i++){
            if(!IsOwned(owner,learned[i],id))continue;
            if(found!=null)return null;
            found=learned[i];
        }
        return found;
    }

    internal static void Capture(Guid encounter)
    {
        if(localEncounter==encounter && LocalProof!=null)return;
        LocalProof=null;localOwner=localSkill=localStarter=IntPtr.Zero;localEncounter=encounter;
        if(encounter==Guid.Empty || !PlayerTeamManager.HasInstance)return;
        var c=PlayerTeamManager.Instance.PlayerDataInstance;
        if(c==null || !c.IsMainCharacter || !RoamingManager.IsRoamingMode)return;
        var k=Find(c);
        var starter=Find(c,StarterId);
        if(k==null || starter==null)return;
        string donor=GuestStarterLoadout.For(c,true), descriptor=GuestCombatDescriptor.For(c);
        if(!GuestStarterLoadout.Valid(donor) || string.IsNullOrEmpty(descriptor))return;
        localOwner=c.Pointer;localSkill=k.Pointer;localStarter=starter.Pointer;
        LocalProof=FormattableString.Invariant($"{descriptor};{starter.TempleteUid}/{starter.Level},{k.TempleteUid}/{k.Level};{donor}");
    }

    internal static bool StillOwns(Guid encounter)
    {
        var c=PlayerTeamManager.HasInstance ? PlayerTeamManager.Instance.PlayerDataInstance : null;
        return encounter==localEncounter && LocalProof!=null && c?.Pointer==localOwner &&
            c.IsMainCharacter && Find(c)?.Pointer==localSkill && Find(c,StarterId)?.Pointer==localStarter;
    }

    internal static string Resolve(string proof,string descriptor)
    {
        if(string.IsNullOrEmpty(proof) || proof.Length>1100 || string.IsNullOrEmpty(descriptor))return null;
        var fields=proof.Split(';');
        return fields.Length==3 && fields[0]==descriptor && fields[1]=="40201/1,40202/1" &&
            GuestStarterLoadout.Valid(fields[2]) ? fields[2] : null;
    }

    // Validate this bounded character against the proven 0.10.1 starter. The
    // digest covers the complete canonical S2 fixture (traits, origin, gear,
    // skills' modifiers, effective stats, fatigue and resources). Subtraction
    // touches only the decoded copy and exactly reverses rank-one Luohan Fist.
    internal static string Foundation(string signed)
    {
        if(!GuestStarterLoadout.TryParse(signed,out var s))return null;
        foreach(var (name,delta) in new[]{("拳掌",10000),("攻击",100000),("武学常识",20000)})
        {
            int i=Array.IndexOf(GuestStarterLoadout.Keys,name);
            byte key=(byte)(64+i);
            if(i<0 || !s.Values.TryGetValue(key,out int value) || value<delta)return null;
            s.Values[key]=value-delta;
        }
        s.Effective[2]-=10;
        s.Effective[5]-=1;
        string baseline=GuestStarterLoadout.Encode(s);
        const string verified="A269C3339BC76C4A5E4388A02CB405987614974712837B9C5679925D6FE8C4F2";
        return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(baseline)))==verified ? baseline : null;
    }

    internal static bool AuthenticatesFoundation(string baseline)
    {
        string donor=Battle.CandidateBattleIdentity.LearnedLoadout;
        return donor!=null && baseline!=null && Foundation(donor)==baseline;
    }
}
