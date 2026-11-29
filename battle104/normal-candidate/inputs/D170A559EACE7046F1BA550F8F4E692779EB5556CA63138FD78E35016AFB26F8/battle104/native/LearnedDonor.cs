using System;
using System.Security.Cryptography;
using System.Text;
using WuLin;

namespace HerosAdventureCoop;

// The side-channel proof and the core volunteer descriptor are sampled from the
// same live donor in the successful Volunteer call, before the next Unity frame.
internal static class LearnedDonor
{
    internal const int SkillId=40202;
    internal static string LocalProof { get; private set; }
    internal const int StarterId=40201;
    private static IntPtr localOwner, localSkill, localStarter;
    private static Guid localEncounter;
    private static int localRank;
    private static string localLoadout;

    internal static bool Supports(int id,int rank) =>
        id==StarterId ? rank==1 : id==SkillId && rank is 1 or 2;

    internal static bool IsOwned(GameCharacterInstance c, KungfuInstance k,int id=SkillId) => c!=null && k!=null &&
        k.TempleteUid==id && Supports(id,k.Level) && k.Templete!=null && k.LevelTemplete!=null &&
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
        LocalProof=localLoadout=null;localOwner=localSkill=localStarter=IntPtr.Zero;localEncounter=encounter;
        if(encounter==Guid.Empty || !PlayerTeamManager.HasInstance)return;
        var c=PlayerTeamManager.Instance.PlayerDataInstance;
        if(c==null || !c.IsMainCharacter || !RoamingManager.IsRoamingMode)return;
        var k=Find(c);
        var starter=Find(c,StarterId);
        if(k==null || starter==null)return;
        string donor=GuestStarterLoadout.For(c,true), descriptor=GuestCombatDescriptor.For(c);
        if(!GuestStarterLoadout.Valid(donor) || string.IsNullOrEmpty(descriptor))return;
        localOwner=c.Pointer;localSkill=k.Pointer;localStarter=starter.Pointer;localRank=k.Level;localLoadout=donor;
        LocalProof=FormattableString.Invariant($"{descriptor};{starter.TempleteUid}/{starter.Level},{k.TempleteUid}/{k.Level};{donor}");
    }

    internal static bool StillOwns(Guid encounter)
    {
        var c=PlayerTeamManager.HasInstance ? PlayerTeamManager.Instance.PlayerDataInstance : null;
        var k=Find(c);
        return encounter==localEncounter && LocalProof!=null && c?.Pointer==localOwner &&
            c.IsMainCharacter && k?.Pointer==localSkill && k.Level==localRank && Find(c,StarterId)?.Pointer==localStarter &&
            SamePersonalBuild(localLoadout,GuestStarterLoadout.For(c,true));
    }

    internal static string Resolve(string proof,string descriptor)
    {
        return ProofRank(proof,descriptor)==0 ? null : proof.Split(';')[2];
    }

    internal static int ProofRank(string proof,string descriptor)
    {
        if(string.IsNullOrEmpty(proof) || proof.Length>1100 || string.IsNullOrEmpty(descriptor))return 0;
        var fields=proof.Split(';');
        if(fields.Length!=3 || fields[0]!=descriptor || !GuestStarterLoadout.Valid(fields[2]))return 0;
        return fields[1] switch {"40201/1,40202/1"=>1,"40201/1,40202/2"=>2,_=>0};
    }

    internal static int AuthenticatedRank => ProofRank(QA.NativeDefenceGate.DonorProof,Battle.CandidateBattleIdentity.Descriptor);

    private static bool NormalizeFatigue(GuestStarterLoadout.Snapshot s)
    {
        if(!s.Stamina)return false;
        foreach(int index in new[]{3,4})
        {
            if(s.Effective[index]!=GuestStarterLoadout.FatigueStat(s.Fatigue,index))return false;
            s.Effective[index]=GuestStarterLoadout.FatigueStat(GuestStarterLoadout.StaminaUid,index);
        }
        s.Fatigue=GuestStarterLoadout.StaminaUid;
        return true;
    }

    internal static bool SamePersonalBuild(string captured,string live)
    {
        if(!GuestStarterLoadout.TryParse(captured,out var a) || !GuestStarterLoadout.TryParse(live,out var b))return false;
        return NormalizeFatigue(a) && NormalizeFatigue(b) && GuestStarterLoadout.Encode(a)==GuestStarterLoadout.Encode(b);
    }

    // This fingerprint is the isolated constructor's supported single-skill foundation.
    // Remove only the learned martial's contribution from a decoded copy. The ranked
    // fighter regenerates its entire martial modifier map from native skill instances
    // and must independently reproduce the authenticated donor before attachment.
    internal static string Foundation(string signed)
    {
        if(!GuestStarterLoadout.TryParse(signed,out var s))return null;
        foreach(var (name,unlearned,index) in new[]{("拳掌",10000,5),("攻击",100000,2),("武学常识",20000,-1)})
        {
            int i=Array.IndexOf(GuestStarterLoadout.Keys,name);
            byte key=(byte)(64+i);
            if(i<0 || !s.Values.TryGetValue(key,out int value) || value<=unlearned)return null;
            int delta=value-unlearned;
            if(delta%10000!=0)return null;
            if(index>=0)s.Effective[index]-=delta/10000;
            s.Values[key]=unlearned;
        }
        if(s.Effective[2]<0 || s.Effective[5]<0)return null;
        string baseline=GuestStarterLoadout.Encode(s);
        if(!NormalizeFatigue(s))return null;
        const string verified="A269C3339BC76C4A5E4388A02CB405987614974712837B9C5679925D6FE8C4F2";
        return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(GuestStarterLoadout.Encode(s))))==verified ? baseline : null;
    }

    internal static bool AuthenticatesFoundation(string baseline)
    {
        string donor=Battle.CandidateBattleIdentity.LearnedLoadout;
        return donor!=null && baseline!=null && Foundation(donor)==baseline;
    }
}
