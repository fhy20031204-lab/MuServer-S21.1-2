using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace MuServer.JoinServer;

/// <summary>
/// WZMD5 password verification for the <c>MD5Encryption</c> login branch
/// (comparison ledger gap G1).
/// <para>
/// Evidence: <c>sub_14000B0D0</c> branches on <c>dword_1402F7E80</c>; when it is
/// nonzero it selects <c>memb__pwd</c>, decodes the column into 16 digest bytes,
/// derives the key index from the lowercased account and calls
/// <c>sub_140001550</c>. That helper loads <c>state[0..3]</c> from
/// <c>dword_1400220B0[key*4 .. +3]</c>, MD5s the supplied plaintext password,
/// then compares all 16 bytes.
/// </para>
/// <para>
/// The 1024-entry key table is read straight out of the unpacked original:
/// <c>dump/unpacked_JoinServer.exe</c> maps <c>dword_1400220B0</c> in the section
/// at VA <c>0x14001F000</c> (raw <c>0x1DA00</c>), so file offset <c>0x20AB0</c>
/// holds the 4096 bytes, all nonzero. It is byte-identical to the S13 reference
/// table, which is why the earlier draft of this file believed the values had to
/// be borrowed. Re-verify with <c>python S21-JoinServer/tools/js_wzmd5_oracle.py</c>
/// (it also recomputes every golden vector with an MD5 written independently of
/// this class). SHA-256 of the 4096 little-endian bytes:
/// <c>84b290cae45541b491dae7e235d623b7b51b432fac0d3cb32c1ab4cf44a586b1</c>.
/// .NET's <see cref="MD5"/> class cannot seed a custom IV, so the
/// compression/finalize logic below is implemented locally.
/// </para>
/// </summary>
internal static class WzMd5
{
    private const int KeyCount = 256;
    private const int DigestLength = 16;

    // Key index -> four MD5 state words. Native dword_1400220B0, read from the
    // unpacked binary at file offset 0x20AB0 (256 groups of 4).
    private static readonly uint[] Md5KeyVal =
    [
        0xB53E0951, 0x17115C7A, 0xF065DA08, 0x89294E3A, // 0000
        0xB3707602, 0x135FB6C4, 0xBE4A0E5A, 0x061A4A5B, // 0001
        0x93F2789D, 0xB5129FF8, 0xF8FBAE4D, 0xF9D3B3C7, // 0002
        0x790C4D61, 0xB04164A9, 0xE36017C3, 0x390EF6B0, // 0003
        0xCB4772D1, 0xFA4591A6, 0x05A4E7DC, 0xDBC3C187, // 0004
        0x2D6DA3AC, 0xC8B9F502, 0x222EF9F9, 0x322B00FC, // 0005
        0x8586DEF3, 0x8F749B0D, 0x3FA96BBC, 0xD6C0E001, // 0006
        0xF8DC5FE9, 0x0390D158, 0xA1FC9A05, 0x9939CFC6, // 0007
        0xEBF8A30E, 0x1B6523B3, 0xCD5224F5, 0x929179BD, // 0008
        0x02A16922, 0x0B8E6031, 0x8812E4EE, 0x1500CB96, // 0009
        0x22E2AB27, 0x47E19322, 0xD7E6F890, 0xB8FFF243, // 0010
        0x7204A95E, 0x857A0918, 0x00B7BEBC, 0x4F475CF4, // 0011
        0x558FDD48, 0xBBB051E2, 0x87AFD194, 0xF0D2B51C, // 0012
        0x704D07A6, 0x1C1D3792, 0x31350F78, 0xEFD8EA69, // 0013
        0xAA462178, 0x1E9AC779, 0x03F39609, 0xE1D228CF, // 0014
        0x26C36B01, 0x76404F29, 0x42D2C129, 0x9C79DD7C, // 0015
        0x494E5FC0, 0x18675B71, 0x73FB2FF8, 0x34C6B5E4, // 0016
        0xBAAFBD77, 0x3BA9BA64, 0x5BD7BBD7, 0xFEF39DB6, // 0017
        0x5BF07F26, 0x53DE7752, 0x000F8368, 0x9078C3E3, // 0018
        0x5459E510, 0x1421E0CB, 0xA68CE58A, 0xBE0E929E, // 0019
        0x08746AB5, 0x74C982A2, 0xD2767C61, 0x9EAEB955, // 0020
        0x1D09CBD5, 0xA96F29E7, 0x4838274B, 0x849125BC, // 0021
        0x77220672, 0x26EEE4EB, 0x107A01EB, 0x063101C2, // 0022
        0x3C0757CD, 0xA15DFE3F, 0x6C246921, 0xF746BC98, // 0023
        0xD1413C67, 0x0F1504B4, 0xE261FB0F, 0x6FC902B0, // 0024
        0xDA9A7200, 0xA4B1C55C, 0x38999315, 0xC0F3C1BB, // 0025
        0x3D1BF59B, 0xD7084C86, 0x717450D4, 0x813D24A9, // 0026
        0x1F0C0277, 0x5C34E8C4, 0xD4DD8D2E, 0x87619AAC, // 0027
        0xE4F61716, 0x278E23E8, 0xE5FBE943, 0xE557CF34, // 0028
        0x32A3F039, 0x6EAECD01, 0x69383F74, 0xF358B1F3, // 0029
        0xEE1B8BE1, 0xA76EF162, 0x663EAE62, 0x43DD6BDA, // 0030
        0x3CA8254E, 0x85E7DE9B, 0x1FF492EF, 0xACA06C19, // 0031
        0x82D23A03, 0xFE711F7C, 0x1A84873B, 0x42986021, // 0032
        0x646288BF, 0x47A68118, 0x1D586CA8, 0x5B0035A5, // 0033
        0xC8630B84, 0xD45F13BF, 0x2C175DD6, 0x8B501794, // 0034
        0xD31B0093, 0x5CB52002, 0x8CABB7A6, 0xA841731F, // 0035
        0xE915E56D, 0xD30036B2, 0xC23D1639, 0xC6CDF6B8, // 0036
        0xB01977D2, 0x6DDA22E0, 0x933659F1, 0x3A2B8D0F, // 0037
        0x0D31B2C5, 0xA11BF0DE, 0x053F9C6E, 0x9AD66617, // 0038
        0x24A6D485, 0x22DEEF3B, 0x5B413C92, 0xBA86EDFE, // 0039
        0x5BFF5994, 0xE67AAAC9, 0x1C65D57D, 0xAF35D038, // 0040
        0x5708FFB3, 0x2288EF9A, 0x0C134690, 0xCF1AFA74, // 0041
        0xFCC7C2E2, 0x4BE3CAFD, 0x2FF6AB6C, 0xAEB09AA3, // 0042
        0x7087DF64, 0x16A28A85, 0xCDF661F3, 0x22AF1CF7, // 0043
        0x18D1D5B8, 0x771FBA02, 0x683C0545, 0x3F102EE1, // 0044
        0x986D5EA0, 0xA5F22884, 0xC63074C4, 0x5A0CBB11, // 0045
        0xD6647A1D, 0x14F6E05E, 0xED7DCA10, 0x091CF279, // 0046
        0xF6006370, 0x78423120, 0x200A660A, 0x20FA3F49, // 0047
        0x5ECA991A, 0xC72FA69B, 0xE602E4D3, 0xB59E50F3, // 0048
        0xB38AD7DB, 0x36580DE0, 0x03CC21CD, 0x1C411127, // 0049
        0xD9491AB6, 0x3A947340, 0x7C133A98, 0xEA5CAFD8, // 0050
        0xF651A0EA, 0x88FC244D, 0x96BE8C15, 0xF5A99734, // 0051
        0x6F2AE5F9, 0x15EBAED6, 0xD6F7B466, 0x512076AE, // 0052
        0xE89EA7A4, 0x16F8DEED, 0x02288FEB, 0x54FA3AF7, // 0053
        0x47B5E2EB, 0xFFFDC1E4, 0x1EF83A46, 0x92B00F00, // 0054
        0xB0B8D411, 0x8713A44B, 0x6E511256, 0xE0FB62F9, // 0055
        0x8A31FA95, 0xA19213F2, 0x795CB43E, 0x54D4E153, // 0056
        0x78E91039, 0x8414DCEC, 0x0382FD5F, 0x427578C0, // 0057
        0x5FE813FE, 0xA3720C89, 0x116C0A59, 0x3F565431, // 0058
        0x65774125, 0xB4C4F05A, 0xE903380D, 0x2130E2D6, // 0059
        0xEF20162E, 0xAC641430, 0x0E70259C, 0xFCFDD021, // 0060
        0xA1AB50DC, 0xC0EB461C, 0x471CAC68, 0x26F40AC3, // 0061
        0x6122EC2E, 0x6431936F, 0x98B0EB11, 0x3390BDAC, // 0062
        0x54CD2666, 0x4F5148BA, 0x45153F78, 0xF989560D, // 0063
        0xDE367B05, 0x75A1F1CE, 0xD57345BF, 0x8BD88358, // 0064
        0xA525A9CC, 0x0ABD5CBC, 0x0D35DA46, 0x41B6303E, // 0065
        0x8EA3ADBB, 0x847C96D6, 0xF0031BAE, 0xAD9D8AB0, // 0066
        0xBDFAC315, 0x98F8ECAB, 0xC4C566D9, 0xA644FFDD, // 0067
        0x98B36959, 0x3C8AEB0E, 0x0FA656E7, 0x41A63B39, // 0068
        0xC4965B49, 0xA3CB5F0F, 0x950DC939, 0xD2FC2B73, // 0069
        0x25AC96E6, 0x429356FE, 0x5BA5DC71, 0xEEBDFC7D, // 0070
        0xE13F5971, 0xD0FB1D6E, 0xA655ED6F, 0x6AA31C87, // 0071
        0x5CD71E6A, 0x415E402F, 0xFB489754, 0x5CA83603, // 0072
        0x3C3EA493, 0xC9538E52, 0x1FE5B882, 0x190439A1, // 0073
        0x667CE8EE, 0xDFB41228, 0x17D66E99, 0x34305253, // 0074
        0xFEDB26BA, 0x369A1A42, 0x2904147A, 0x85E6EC4A, // 0075
        0x6AE3DC78, 0xC45D3271, 0xD9994847, 0x1E1DB6F6, // 0076
        0x4F5DC6EB, 0xBE9729C7, 0xECFCE860, 0x56109D08, // 0077
        0x9153E213, 0x99210A93, 0x67D70F66, 0xC137CC73, // 0078
        0x560E6C30, 0x0A132368, 0x8F131C3B, 0x354BB266, // 0079
        0x0316E2C4, 0x06C80015, 0xE9D9AAFF, 0xC646FB52, // 0080
        0x3C340090, 0xC2D670AD, 0x3A929713, 0xCA5F94E9, // 0081
        0xE772C495, 0xB2197E7F, 0x88E70118, 0xD411AA1C, // 0082
        0x28186B14, 0x8DA8781E, 0x17C143F0, 0xBC14AB1B, // 0083
        0x65B0708D, 0x46DDEB5A, 0x6B48FCBC, 0x94614358, // 0084
        0x430293C2, 0x1351A344, 0x4BE707DB, 0xB3325F83, // 0085
        0xA717CFB4, 0x69DCAF2D, 0xBC4683F0, 0xAEFE2D8E, // 0086
        0xB53961A4, 0xFD985AA6, 0x014DCBDB, 0x598019A9, // 0087
        0xD2F1C713, 0xC4DE3280, 0xA0277EBE, 0xC9B0D046, // 0088
        0xA507BDC2, 0xF34703CC, 0x5F3C77F9, 0x53C73F16, // 0089
        0x118441B1, 0xFFABDBDC, 0x4134D52D, 0x8D3F9409, // 0090
        0x3BB29022, 0x9C24083F, 0x8DFAF43C, 0x4CCF3B51, // 0091
        0x8A1A2697, 0xC10A14C7, 0xC7B57045, 0xA472E15E, // 0092
        0xA183C0CE, 0xA1F8CF86, 0xB4CF28AC, 0xEA6073E2, // 0093
        0x65F95CCB, 0xB2C545CB, 0x5AF2370F, 0xB3121FCE, // 0094
        0xFCC237CE, 0xA98AC229, 0xFC05FC51, 0xD5425152, // 0095
        0xCB69CD57, 0x7BA2D470, 0x20321392, 0x65E7B6E0, // 0096
        0x77B7DB28, 0x5DA447B1, 0x8CE35834, 0xB63C3B28, // 0097
        0xE4B45F42, 0xC46A2A3D, 0x44BFEAD7, 0x5FB90E1C, // 0098
        0x37AA96E6, 0x650CC8A5, 0x8DB0255C, 0x35189BEC, // 0099
        0xD721FC95, 0x34E4AFBA, 0xECDFA6E4, 0x4C508F0A, // 0100
        0x67E24F10, 0x688BAC8D, 0x26B549D1, 0xF99CD827, // 0101
        0xCDF78B57, 0x74DACB6F, 0x41DB2DC3, 0xD274A233, // 0102
        0x2DA8EEAC, 0x0FE95BF2, 0x803AAE9C, 0xAB915A60, // 0103
        0xED7FF490, 0x2C12E7E5, 0x6AFB697C, 0x99ECAD1E, // 0104
        0xB1445AC4, 0x01EE3D5A, 0xC2863AC4, 0xF2BE891F, // 0105
        0x60011F49, 0x035669A3, 0x8F864015, 0x4A811A53, // 0106
        0x1CFE7D5F, 0xE662BA50, 0x15E3D751, 0x77EDCDEC, // 0107
        0x4DC4F489, 0xA16CBB31, 0xDAC69C98, 0x8DFB4F5B, // 0108
        0x961D3E86, 0x680C3A59, 0xA1976C4C, 0xE2E48E50, // 0109
        0xDD125B58, 0xAF1C4318, 0x7101640C, 0x0922B6BD, // 0110
        0x46EB8540, 0x2DB525FF, 0x8DEBE1BC, 0xDA6C34D2, // 0111
        0x37313CBE, 0xD5306BDF, 0x7C80807A, 0x67BDB501, // 0112
        0x55AE3A95, 0xDD25E3C9, 0x02271EA9, 0x074D27FB, // 0113
        0x856A7FC4, 0xBA6E9A0E, 0x248BD7E9, 0x4E96B6B0, // 0114
        0xEBAF468D, 0x2124DC3F, 0x27930A1B, 0x124FCF51, // 0115
        0xEC050C71, 0x07A0372E, 0x90695361, 0x67732051, // 0116
        0x2E368F31, 0xA17A78EA, 0x25778F1B, 0xA33A955E, // 0117
        0x964ACBCE, 0x638CACC6, 0xEA64DBEB, 0x5A1D5B6C, // 0118
        0x498BFE88, 0x04EE2051, 0x231A94B0, 0x61D5DFAA, // 0119
        0xAB81A4E1, 0x77FB605E, 0x57C2588D, 0xCE5CCF89, // 0120
        0x62F57B9A, 0xF24A3AFD, 0x4AC502E3, 0xF5E916BB, // 0121
        0x52F180B4, 0xEBB4BB7E, 0x01CCB051, 0x6CF7E431, // 0122
        0xA2BDEF70, 0x15543074, 0xC2C0BFBB, 0x063EA31B, // 0123
        0xB4E3454F, 0x668125AF, 0x10CACC3F, 0xDBB802EB, // 0124
        0x302C4011, 0x12D56840, 0xB253B440, 0x3D9CEC52, // 0125
        0xF99FDDB8, 0x90280678, 0xAC04945E, 0xC3659140, // 0126
        0x35885885, 0x94944CE8, 0x42C6C97A, 0x42CB5BE6, // 0127
        0x486D2EF9, 0x1272C662, 0xFBC1F0B6, 0xCEC7F9B7, // 0128
        0xD8191DD5, 0x415B42F5, 0x9C60E772, 0xBC925761, // 0129
        0xC995221A, 0x9427CDF4, 0x284BC94F, 0xA2A6A2D8, // 0130
        0x42297908, 0xC1F0B4EE, 0xE56AF42F, 0x54BB474B, // 0131
        0xA65EA021, 0xBD0F84B6, 0x59E80532, 0xE7CAF42B, // 0132
        0x9AFE5326, 0xBD1C095B, 0x482CD9B9, 0xB10C952A, // 0133
        0x04128F18, 0x36F15130, 0xB7E18E66, 0x46FA5839, // 0134
        0x09E19238, 0xDDA7A9C5, 0xEBEE7F19, 0x7C4EA888, // 0135
        0x0EF7D906, 0xA6979DEB, 0x697E4AF3, 0x66003489, // 0136
        0xB71A2045, 0xC859FCB3, 0xF6F8CD56, 0x5C48E8EC, // 0137
        0xE95565F4, 0xB6C7D16E, 0x970623E2, 0xF1A2F1A3, // 0138
        0xCBF1E455, 0x27FA6AAD, 0x9291AA78, 0xFAC4BDDF, // 0139
        0xC0761BE9, 0x0E4A5341, 0x6BC3003A, 0x8CA9F810, // 0140
        0x6DAEC671, 0xA1515B3B, 0xE7030088, 0xFD888FE8, // 0141
        0xB9A1E3ED, 0x55E88DED, 0x0BFBC803, 0xE1DCB057, // 0142
        0xC798AE9F, 0xDF2737E6, 0x1C94B68C, 0x0E5EC68F, // 0143
        0xFC1DA508, 0x3468E5F9, 0x9FF76545, 0x98058000, // 0144
        0xFEF884E9, 0x88446635, 0x598DB48F, 0xD50CCA5C, // 0145
        0xB2334943, 0x5294C5ED, 0x50FFBE09, 0x59EAD294, // 0146
        0x3D163057, 0x457050B1, 0xC836E296, 0xF95A04D8, // 0147
        0x032BB7A5, 0x58329452, 0x455ABB56, 0xCB550D9A, // 0148
        0xAA3A9BF0, 0xBE735DE0, 0x8ED628AB, 0x2312DA8A, // 0149
        0x164DD837, 0xED0BBAAE, 0xA8524435, 0x960C989A, // 0150
        0x6DACABBC, 0x9A14F64C, 0xD6B66ED5, 0xFAFAB5FA, // 0151
        0x14E09200, 0xBAE79F8C, 0x9E2D41AD, 0x63D7DD1C, // 0152
        0xAFB349C3, 0x821C817D, 0xC61F9C1D, 0x27DCFEB1, // 0153
        0x242ECE08, 0x668EAB71, 0x51349AC6, 0xDA8043A9, // 0154
        0x98995E0E, 0x1D5468FA, 0x86579A89, 0x517E1B36, // 0155
        0x6F7D7557, 0x9AC746E7, 0xE9AF3888, 0xA2CD32C8, // 0156
        0x4FA4D0A4, 0x1481114B, 0x3FA65024, 0x21A87611, // 0157
        0x1D166DF6, 0xFE5BD875, 0x8DE601FC, 0x64881202, // 0158
        0xFD1D898D, 0x0E6EE6F8, 0x1956A6F3, 0x3E2475CB, // 0159
        0x5541A0EC, 0x3913C9A4, 0x6620DE29, 0xC7774CDE, // 0160
        0xC94C6FD2, 0xB4E24D89, 0x3BAE8500, 0x52B982EB, // 0161
        0x3F46F441, 0xF4B581FA, 0x9CA7B718, 0x746346E4, // 0162
        0xDC786C7A, 0xAEA4B087, 0xCEF5D352, 0x022E04F9, // 0163
        0x046C53FD, 0xD6096801, 0x56C175CF, 0x1213699C, // 0164
        0x5DEA678D, 0xA37D767A, 0xF9747AF1, 0xF84C637E, // 0165
        0xCCFCA429, 0x88D9E641, 0xBCB7FE58, 0x4A511D8F, // 0166
        0x75EB4714, 0x3B3507E8, 0xE57360E6, 0xDCDB0601, // 0167
        0xBE3ECFCD, 0xB1EB6441, 0xF8D13CBB, 0xC4E3CB44, // 0168
        0x4CC1F615, 0x1F94CB5B, 0xB9396F38, 0x55A3570A, // 0169
        0x037ABBEF, 0xFA084889, 0x2F5616FE, 0x2792D943, // 0170
        0x09B45B9B, 0xF7622A5A, 0x9E108DEF, 0x0C6BBD21, // 0171
        0xC2F85299, 0x0BF8FCA1, 0x8C90732B, 0x1B26B115, // 0172
        0xD50E5EAB, 0x6A668C6E, 0xBC3EA414, 0xA9FDA0CF, // 0173
        0x24FF7BD2, 0x8B83E612, 0x34C53D49, 0x4A67B941, // 0174
        0xD715E74F, 0x2169591D, 0x3A0C9BAD, 0xD31F689B, // 0175
        0x51D91EA3, 0x23717062, 0x523E5B61, 0x591D5B4F, // 0176
        0x3813DE8E, 0xC433F9F2, 0x41C25AC5, 0x329A7E0E, // 0177
        0x70CC2412, 0x7A89011C, 0x0C43B57A, 0xF30FFEC8, // 0178
        0x1F4E2B71, 0xFA8CD472, 0xF8A8C961, 0x6F3548AE, // 0179
        0xAA21732A, 0x399400C5, 0x8A1B339C, 0xBE060933, // 0180
        0xB50FB7FE, 0x6B3C5227, 0x8806D08B, 0x32BA2F06, // 0181
        0x2620F4F0, 0x075BD7E7, 0xF510BDCF, 0x62CAE618, // 0182
        0x219D683F, 0xC00ADC98, 0x1823574A, 0x22EF9C9B, // 0183
        0x0D108F6E, 0x8DA3ED09, 0x75683B1C, 0x8823FCFF, // 0184
        0x8C42273C, 0xA1BFD84D, 0xD14846A7, 0xE89EF5F7, // 0185
        0x863B2DAB, 0x7237AAB4, 0x316C958A, 0xD8D9B371, // 0186
        0x1E44DDFC, 0xB523B0CF, 0xDBBD85A8, 0x2C8DA3A1, // 0187
        0xBAE7B4AF, 0x5FDE766F, 0x5264B322, 0xF9B373F5, // 0188
        0xFEEC7087, 0xA5FECAA5, 0x5DCAFC58, 0x95850F21, // 0189
        0xD05D0E83, 0xFC5FB9C2, 0xFF987DEB, 0x947AA414, // 0190
        0x5582CAE5, 0x18189057, 0x7FB794BC, 0xCB4DA000, // 0191
        0xF1E5212E, 0xF083DB35, 0x614FDCED, 0x50F6AE55, // 0192
        0x4A4ED11F, 0xB739686E, 0x6BCB33DE, 0x77AFBDC5, // 0193
        0x45C6D7B8, 0xE4124451, 0xA0D3B630, 0xD6EFFA40, // 0194
        0x06976F3B, 0x2A28BC71, 0x464FC2C5, 0x4171D0F8, // 0195
        0xF34A162A, 0x7FD45D9D, 0xE36AF5BD, 0xCD2DEE5D, // 0196
        0xB1A78B44, 0x18AEF3E8, 0x3B8B2A79, 0xD05C4021, // 0197
        0x24B7C88B, 0x6A908CA2, 0x525D7F9B, 0xDE77F335, // 0198
        0x72C40C3F, 0x2A93755B, 0x6FC75103, 0xCD3875C9, // 0199
        0xFF56D4E3, 0x4C103AE6, 0x17F43ED2, 0xB197724F, // 0200
        0x7137DC36, 0x079FAA53, 0x0D4B216A, 0xDFCDD777, // 0201
        0xAD6F223A, 0xCE1AD0F3, 0x5776186B, 0xED53D133, // 0202
        0xD748E230, 0x5799FA58, 0x3B5E81B6, 0xAFE2CEB4, // 0203
        0x554A9A99, 0x9877B451, 0x3D2DF76D, 0x3A747A6A, // 0204
        0xCC3E0636, 0xC44BCDF0, 0x214A58EF, 0xE441C207, // 0205
        0x202E2407, 0x51EF5086, 0xEE5FC2E0, 0x42C2D37B, // 0206
        0x7763304F, 0xF47B8BA5, 0xE955901E, 0x27B01BF8, // 0207
        0x3665A88D, 0xA1490B1C, 0x955561CC, 0xAA0446EE, // 0208
        0x01FD4883, 0x8FF29CFE, 0xB8C8104B, 0x20F8410F, // 0209
        0xBE350E32, 0x324F4C9B, 0x5857BB3A, 0x1D04394C, // 0210
        0x915536DA, 0x3E786883, 0xB9EBC07C, 0x76E19CD5, // 0211
        0xE0E73EFE, 0xA9C77D89, 0x5FACBA31, 0x4188161C, // 0212
        0x50B3E25D, 0xA9D558BD, 0x110588BB, 0xD23294D1, // 0213
        0xC6C220F9, 0xB17A0570, 0xD39E45BA, 0xBE5944E6, // 0214
        0x665E3513, 0x77D0D233, 0xEB60500F, 0xDBB5928C, // 0215
        0x95109D2C, 0xF0304CD7, 0xDC7344DC, 0x3D3F2B33, // 0216
        0xFAA01505, 0x50323F6D, 0x6D420081, 0x3A30FC8C, // 0217
        0x78179B9E, 0x0EB0BA47, 0xA174A09F, 0x66013389, // 0218
        0x34BF6B39, 0xDEC308F4, 0xBFF48017, 0x966C3C5B, // 0219
        0x95210357, 0xB4C4B747, 0x4BE93F0B, 0xE069C473, // 0220
        0x3D0420B9, 0xC64B934F, 0x0ABEB8DB, 0x9831B881, // 0221
        0x1474BE60, 0x8A32AB5F, 0x011A0A29, 0x543D4676, // 0222
        0x3DB71A8D, 0xB3924A06, 0x76E791D5, 0xE846DA84, // 0223
        0x1E58B3C0, 0x37C3FE17, 0xEC4EE900, 0x6946211C, // 0224
        0x5B2043BB, 0x4B5F94A2, 0x2AB9F10C, 0x2D7509EE, // 0225
        0xDB17C97F, 0x643F18F8, 0x34CFC598, 0xC84CBDEC, // 0226
        0xC087824D, 0x367CD8AA, 0x4F7AC288, 0x0F84AC46, // 0227
        0x72F8EAA6, 0xB86E6189, 0x00E384FA, 0x1817836E, // 0228
        0x9433BE4A, 0x1DAF80A6, 0x0C73EA51, 0x383C2D15, // 0229
        0x0B42FD3C, 0xDC184252, 0x78D3102D, 0x026ED92B, // 0230
        0xFE6DE1BB, 0xA8C1F31F, 0x8AEC5370, 0x4D65F3E2, // 0231
        0xD03EE949, 0x770421DC, 0xC6E74F39, 0x2E1A28AA, // 0232
        0x267DD2A7, 0x7E7A999C, 0xF02CE3EC, 0xF9C76635, // 0233
        0xE73498D6, 0x32FB67AE, 0x0F662B27, 0x43E4D973, // 0234
        0x35AB7916, 0x48A1DAA5, 0x677D84CD, 0xE229EE96, // 0235
        0x786BF1E9, 0xB5C57D51, 0x7E9A8BFE, 0xEA91520F, // 0236
        0x533FBE11, 0xAD001EC2, 0x17251D1B, 0xB055F38E, // 0237
        0xAC2DDC8D, 0xA72AC94B, 0x38C956C6, 0xCAECFD05, // 0238
        0xA780899E, 0x565DCD7C, 0x276D95DF, 0x0C11DDA4, // 0239
        0xAAC041C7, 0xB0F2B526, 0x683C7688, 0x8CBC41DD, // 0240
        0x5AB7C2C8, 0xEA814F5A, 0xC09DD621, 0x9E261461, // 0241
        0x9B6D08A1, 0x79E4A869, 0x343BD24B, 0xD7C88520, // 0242
        0x932C5194, 0x12340CE5, 0x09FDC7E7, 0x0D5C004C, // 0243
        0xA77C1A22, 0xAAC90A9D, 0xC40D5217, 0x54D93355, // 0244
        0x7B271E0C, 0x763D6DA3, 0x2BD5503B, 0x017A0AED, // 0245
        0xF5355D52, 0xEB694249, 0x41FCDEF4, 0xAAB7B204, // 0246
        0x3AF01237, 0xBD66D81E, 0x4D6C5924, 0x244A98CC, // 0247
        0xAEE0BA3A, 0xE28CBAF5, 0xD34E5EEB, 0x822A6AB6, // 0248
        0xF7CE131D, 0x9075B6DE, 0x980BCAAB, 0x1B921472, // 0249
        0xF9C419E1, 0x3AFAD92A, 0xA14CBA03, 0x84FAC3F1, // 0250
        0xDB0B0AC7, 0x96337069, 0x34FA8BD6, 0x911BE466, // 0251
        0xFF2A6350, 0x997A076E, 0xD43EDA45, 0x57EE2540, // 0252
        0x0DEDE03C, 0x78686C49, 0x488185AF, 0x2CAD7230, // 0253
        0xE85A7E8D, 0xA8D6AC4C, 0x936CA7B7, 0xA4D0F828, // 0254
        0xB5BD7B84, 0xDDDC1406, 0xFCE89E3E, 0x94102459, // 0255
    ];

    private static readonly uint[] StandardState = [0x67452301, 0xEFCDAB89, 0x98BADCFE, 0x10325476];

    private static readonly uint[] RoundConstants =
    [
        0xD76AA478, 0xE8C7B756, 0x242070DB, 0xC1BDCEEE,
        0xF57C0FAF, 0x4787C62A, 0xA8304613, 0xFD469501,
        0x698098D8, 0x8B44F7AF, 0xFFFF5BB1, 0x895CD7BE,
        0x6B901122, 0xFD987193, 0xA679438E, 0x49B40821,
        0xF61E2562, 0xC040B340, 0x265E5A51, 0xE9B6C7AA,
        0xD62F105D, 0x02441453, 0xD8A1E681, 0xE7D3FBC8,
        0x21E1CDE6, 0xC33707D6, 0xF4D50D87, 0x455A14ED,
        0xA9E3E905, 0xFCEFA3F8, 0x676F02D9, 0x8D2A4C8A,
        0xFFFA3942, 0x8771F681, 0x6D9D6122, 0xFDE5380C,
        0xA4BEEA44, 0x4BDECFA9, 0xF6BB4B60, 0xBEBFBC70,
        0x289B7EC6, 0xEAA127FA, 0xD4EF3085, 0x04881D05,
        0xD9D4D039, 0xE6DB99E5, 0x1FA27CF8, 0xC4AC5665,
        0xF4292244, 0x432AFF97, 0xAB9423A7, 0xFC93A039,
        0x655B59C3, 0x8F0CCC92, 0xFFEFF47D, 0x85845DD1,
        0x6FA87E4F, 0xFE2CE6E0, 0xA3014314, 0x4E0811A1,
        0xF7537E82, 0xBD3AF235, 0x2AD7D2BB, 0xEB86D391,
    ];

    private static readonly int[] RotationShifts =
    [
        7, 12, 17, 22, 7, 12, 17, 22, 7, 12, 17, 22, 7, 12, 17, 22,
        5, 9, 14, 20, 5, 9, 14, 20, 5, 9, 14, 20, 5, 9, 14, 20,
        4, 11, 16, 23, 4, 11, 16, 23, 4, 11, 16, 23, 4, 11, 16, 23,
        6, 10, 15, 21, 6, 10, 15, 21, 6, 10, 15, 21, 6, 10, 15, 21,
    ];

    static WzMd5()
    {
        if (Md5KeyVal.Length != KeyCount * 4)
        {
            throw new InvalidOperationException(
                $"MD5 key table must contain {KeyCount * 4} entries, found {Md5KeyVal.Length}.");
        }
    }

    /// <summary>Raw key table, exposed for the self-test's length/spot checks.</summary>
    internal static ReadOnlySpan<uint> KeyTable => Md5KeyVal;

    /// <summary>
    /// Native key index: <c>(sum(account chars) - 86) &amp; 0xFF</c> over the
    /// lowercased account. The pseudo-code accumulates <c>account[i] + 17</c>
    /// and subtracts <c>17 * strlen(account)</c>, which is the same value.
    /// </summary>
    internal static int AccountKey(string account)
    {
        string normalized = JoinProtocol.NormalizeAccount(account);
        int sum = 0;
        foreach (char character in normalized)
        {
            sum += character;
        }

        return (sum - 86) & 0xFF;
    }

    /// <summary>MD5 of the password seeded with the key table's state words.</summary>
    internal static void ComputeDigest(ReadOnlySpan<byte> password, int keyIndex, Span<byte> digest16)
    {
        if ((uint)keyIndex >= KeyCount)
        {
            throw new ArgumentOutOfRangeException(nameof(keyIndex));
        }

        if (digest16.Length < DigestLength)
        {
            throw new ArgumentException($"Digest buffer must be at least {DigestLength} bytes.", nameof(digest16));
        }

        ComputeDigestCore(password, Md5KeyVal.AsSpan(keyIndex * 4, 4), digest16);
    }

    /// <summary>
    /// Standard-IV MD5, used by the self-test to cross-check the core against
    /// <see cref="MD5.HashData(ReadOnlySpan{byte})"/>.
    /// </summary>
    internal static void ComputeDigestWithStandardIv(ReadOnlySpan<byte> password, Span<byte> digest16)
    {
        if (digest16.Length < DigestLength)
        {
            throw new ArgumentException($"Digest buffer must be at least {DigestLength} bytes.", nameof(digest16));
        }

        ComputeDigestCore(password, StandardState, digest16);
    }

    /// <summary>Uppercase hex WZMD5 digest, i.e. the database <c>memb__pwd</c> form.</summary>
    internal static string ComputeHex(string password, string account) =>
        ComputeHex(Encoding.UTF8.GetBytes(password), account);

    /// <summary>
    /// Raw-byte overload. The native hashes the wire bytes verbatim
    /// (<c>strlen</c> + <c>MD5::update</c> over the frame window), so a password
    /// containing <c>0x80-0xFF</c> must not be routed through a string decode:
    /// ASCII decoding replaces those bytes with <c>'?'</c> and changes the digest.
    /// </summary>
    internal static string ComputeHex(ReadOnlySpan<byte> password, string account)
    {
        Span<byte> digest = stackalloc byte[DigestLength];
        ComputeDigest(password, AccountKey(account), digest);
        return Convert.ToHexString(digest);
    }

    /// <summary>
    /// Decodes a stored <c>memb__pwd</c> value the way <c>sub_14000B0D0</c> does:
    /// each character becomes <c>c &lt; 'A' ? c - '0' : c - 'A' + 10</c>, the
    /// first character of a pair supplies the high nibble, decoding stops at NUL
    /// or after 16 bytes, and untouched bytes stay zero. The native routine has
    /// no charset validation: lowercase letters (and any other character) are
    /// decoded by the same arithmetic and simply fail the digest comparison.
    /// Returns false only for an empty/NUL-first value, which carries no digest.
    /// </summary>
    internal static bool TryParseStoredDigest(string? stored, Span<byte> digest16)
    {
        if (digest16.Length < DigestLength)
        {
            throw new ArgumentException($"Digest buffer must be at least {DigestLength} bytes.", nameof(digest16));
        }

        Span<byte> digest = digest16[..DigestLength];
        digest.Clear();
        if (string.IsNullOrEmpty(stored) || stored[0] == '\0')
        {
            return false;
        }

        int byteIndex = 0;
        for (int charIndex = 0; charIndex < stored.Length && byteIndex < DigestLength; charIndex++)
        {
            char value = stored[charIndex];
            if (value == '\0')
            {
                break;
            }

            int nibble = value < 'A' ? value - '0' : value - 'A' + 10;
            if ((charIndex & 1) == 0)
            {
                digest[byteIndex] = (byte)(16 * nibble);
            }
            else
            {
                digest[byteIndex] |= (byte)nibble;
                byteIndex++;
            }
        }

        return true;
    }

    /// <summary>
    /// Full native check: decode <paramref name="storedHash"/>, hash the password
    /// under the account-derived key and compare all 16 bytes.
    /// </summary>
    internal static bool Verify(string password, string? storedHash, string account) =>
        Verify(Encoding.UTF8.GetBytes(password), storedHash, account);

    /// <summary>
    /// Raw-byte overload used by the login path: see
    /// <see cref="ComputeHex(ReadOnlySpan{byte}, string)"/> for why the wire bytes
    /// must not be round-tripped through a string.
    /// </summary>
    internal static bool Verify(ReadOnlySpan<byte> password, string? storedHash, string account)
    {
        Span<byte> expected = stackalloc byte[DigestLength];
        if (!TryParseStoredDigest(storedHash, expected))
        {
            return false;
        }

        Span<byte> actual = stackalloc byte[DigestLength];
        ComputeDigest(password, AccountKey(account), actual);
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    private static void ComputeDigestCore(ReadOnlySpan<byte> password, ReadOnlySpan<uint> initialState, Span<byte> digest16)
    {
        // Standard MD5 padding: 0x80, zeros, then the 64-bit little-endian bit
        // length. The S13 reference uses the same update/finalize sequence; only
        // the initial state differs.
        int paddedLength = ((password.Length + 8) / 64 + 1) * 64;
        Span<byte> buffer = stackalloc byte[256];
        if (paddedLength > buffer.Length)
        {
            buffer = new byte[paddedLength];
        }

        buffer = buffer[..paddedLength];
        buffer.Clear();
        password.CopyTo(buffer);
        buffer[password.Length] = 0x80;
        BinaryPrimitives.WriteUInt64LittleEndian(buffer[^8..], (ulong)password.Length * 8);

        uint state0 = initialState[0];
        uint state1 = initialState[1];
        uint state2 = initialState[2];
        uint state3 = initialState[3];
        Span<uint> words = stackalloc uint[16];

        for (int offset = 0; offset < paddedLength; offset += 64)
        {
            for (int index = 0; index < 16; index++)
            {
                words[index] = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(offset + (index * 4), 4));
            }

            uint a = state0;
            uint b = state1;
            uint c = state2;
            uint d = state3;
            for (int round = 0; round < 64; round++)
            {
                uint f;
                int wordIndex;
                if (round < 16)
                {
                    f = (b & c) | (~b & d);
                    wordIndex = round;
                }
                else if (round < 32)
                {
                    f = (d & b) | (~d & c);
                    wordIndex = ((5 * round) + 1) & 15;
                }
                else if (round < 48)
                {
                    f = b ^ c ^ d;
                    wordIndex = ((3 * round) + 5) & 15;
                }
                else
                {
                    f = c ^ (b | ~d);
                    wordIndex = (7 * round) & 15;
                }

                uint rotated = BitOperations.RotateLeft(
                    a + f + RoundConstants[round] + words[wordIndex],
                    RotationShifts[round]);
                a = d;
                d = c;
                c = b;
                b += rotated;
            }

            state0 += a;
            state1 += b;
            state2 += c;
            state3 += d;
        }

        BinaryPrimitives.WriteUInt32LittleEndian(digest16, state0);
        BinaryPrimitives.WriteUInt32LittleEndian(digest16[4..], state1);
        BinaryPrimitives.WriteUInt32LittleEndian(digest16[8..], state2);
        BinaryPrimitives.WriteUInt32LittleEndian(digest16[12..], state3);
    }
}
