namespace MuServer.EXDataServer;

internal static class ExSchemaContract
{
    internal static readonly string[] Tables =
    [
        "T_FriendMain", "T_FriendList", "T_WaitFriend", "T_FriendMail",
        "PersonalShopRenewalList", "CashShopData", "PentagramJewel", "WingCoreItem",
        "PartyRenewaInfo", "PartyRenewalMemberList", "T_PartyMatchingRecruitInfo",
        "T_PartyMatching", "T_WaitPartyMatching", "T_CGuid", "Character", "GremoryCase",
        // EX30-01/02 rewrite-companion surface (sql/003): wallet settlement ledger.
        "EXDSShopWalletLedger",
    ];
    internal static readonly string[] Procedures =
    [
        "WZ_UserGuidCreate", "WZ_WaitFriendAdd", "WZ_WaitFriendDel", "WZ_FriendAdd", "WZ_FriendDel",
        "WZ_WriteMail", "WZ_DelMail", "GremoryCaseAddItem", "WZ_DeleteWaitPartyMatchingList",
        "WZ_InsertPartyMatchingList", "WZ_GetPartyMatchingList", "WZ_GetPartyMatchingListCount",
        "WZ_GetPartyMatchingListJoinAble", "WZ_GetPartyMatchingListJoinAbleTotalCount",
        "WZ_GetPartyMatchingListKeyword", "WZ_GetPartyMatchingRandom", "WZ_GetPartyMatchingWaitList",
        "WZ_GetPartyMatchingWaitListForLeader", "WZ_GetPartyMatchingWaitMemberInfo",
        "WZ_InsertWaitPartyMatching", "WZ_UpdatePartyMatchingList", "WZ_UpdatePartyMatchingMemberCount",
        "WZ_DeletePartyMatchingList", "WZ_GetPartyMatchingPassWordInfo",
    ];
    internal static string CountObjects(string[] names, string type, string alias) =>
        $"(SELECT COUNT(*) FROM sys.objects WHERE schema_id=SCHEMA_ID('dbo') AND type='{type}' AND name IN (" +
        string.Join(",", names.Select(n => "'" + n + "'")) + $")) AS {alias}";
}
