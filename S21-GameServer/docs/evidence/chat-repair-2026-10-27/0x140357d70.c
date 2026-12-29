// Source: ida_pseudo\GameServer_pseudo\shard_014.json key 0x140357d70
int __fastcall sub_140357D70(__int64 n916916417)
{
  __int64 v1; // r13
  int v3; // kr00_4
  __int64 v4; // rax
  int v5; // eax
  __int64 v6; // xmm0_8
  __int64 v7; // rsi
  unsigned int v8; // ebx
  __int64 v9; // rcx
  bool v10; // zf
  unsigned int v11; // ebp
  int v12; // eax
  __int64 v13; // xmm0_8
  int n0x6590_1; // r15d
  unsigned int n0x6590; // edi
  __int64 v16; // rdx
  __int16 v17; // r12
  __int64 v18; // rcx
  __int64 v19; // rdi
  __int64 v20; // rcx
  __int64 v21; // xmm0_8
  __int64 *v22; // rdx
  __int64 v23; // rcx
  int v24; // eax
  unsigned int i; // esi
  __int64 v26; // rcx
  __int64 v27; // rsi
  __int64 n80; // rdi
  int v30; // [rsp+20h] [rbp-88h]
  __int16 n1217; // [rsp+50h] [rbp-58h] BYREF
  char v32; // [rsp+52h] [rbp-56h]
  char v33; // [rsp+53h] [rbp-55h]
  _BYTE Str2[11]; // [rsp+58h] [rbp-50h] BYREF
  _BYTE Str1[11]; // [rsp+68h] [rbp-40h] BYREF
  __int64 v36; // [rsp+90h] [rbp-18h]

  v3 = *(unsigned __int8 *)(n916916417 + 7) - 2;
  v36 = v1;
  LODWORD(v4) = v3;
  switch ( v3 )
  {
    case 0:
      v5 = *(_DWORD *)(n916916417 + 17);
      *(_QWORD *)Str2 = *(_QWORD *)(n916916417 + 10);
      v6 = *(_QWORD *)(n916916417 + 21);
      *(_DWORD *)&Str2[7] = v5;
      Str1[8] = *(_BYTE *)(n916916417 + 29);
      *(_QWORD *)Str1 = v6;
      v4 = sub_140291720(n916916417, Str1);
      v7 = v4;
      if ( v4 )
      {
        v8 = 0;
        while ( 1 )
        {
          if ( *(_BYTE *)(v8 + v7 + 1088) == 1 )
          {
            LODWORD(v4) = j_strcmp((const char *)(v7 + 11LL * v8 + 47), Str2);
            if ( !(_DWORD)v4 )
              break;
          }
          if ( (int)++v8 >= 80 )
            return v4;
        }
        *(_WORD *)(v7 + 2LL * v8 + 928) = -1;
        --*(_BYTE *)(v7 + 45);
        *(_BYTE *)(v8 + v7 + 1168) = -1;
        LODWORD(v4) = sub_140292460(v9, v7);
      }
      break;
    case 1:
    case 2:
    case 3:
    case 4:
    case 5:
    case 6:
    case 7:
    case 8:
    case 9:
    case 10:
    case 11:
    case 12:
    case 13:
    case 14:
    case 15:
    case 16:
    case 17:
    case 18:
    case 19:
    case 20:
    case 21:
    case 22:
    case 23:
    case 24:
    case 25:
    case 26:
    case 27:
    case 28:
    case 29:
    case 30:
    case 31:
    case 32:
    case 33:
    case 34:
    case 35:
    case 36:
    case 37:
    case 38:
    case 39:
    case 40:
    case 41:
    case 42:
    case 43:
    case 44:
    case 45:
    case 50:
    case 55:
    case 56:
    case 57:
    case 58:
    case 59:
    case 60:
    case 61:
    case 62:
    case 63:
    case 64:
    case 65:
    case 66:
    case 67:
    case 68:
    case 69:
    case 70:
    case 71:
    case 72:
    case 73:
    case 74:
    case 75:
    case 76:
    case 77:
    case 80:
    case 81:
    case 82:
    case 83:
    case 84:
    case 85:
    case 86:
    case 87:
    case 88:
    case 89:
    case 90:
    case 91:
    case 92:
    case 93:
    case 94:
    case 95:
    case 96:
    case 97:
    case 98:
    case 99:
    case 100:
    case 101:
    case 102:
    case 103:
    case 104:
    case 105:
    case 106:
    case 107:
    case 108:
    case 109:
    case 110:
    case 111:
    case 112:
    case 113:
    case 114:
    case 115:
    case 116:
    case 117:
    case 118:
    case 119:
    case 120:
    case 121:
    case 122:
    case 123:
    case 124:
    case 125:
    case 126:
    case 127:
    case 128:
    case 129:
    case 130:
    case 131:
    case 132:
    case 133:
    case 134:
    case 135:
    case 136:
    case 137:
    case 138:
    case 139:
    case 140:
    case 141:
    case 142:
    case 143:
    case 144:
    case 145:
    case 146:
    case 147:
    case 148:
    case 149:
    case 150:
    case 151:
    case 152:
    case 153:
    case 154:
    case 155:
    case 156:
    case 157:
    case 158:
    case 159:
    case 160:
    case 161:
    case 162:
    case 163:
    case 164:
    case 165:
    case 166:
    case 167:
    case 168:
    case 169:
    case 170:
    case 171:
    case 172:
    case 173:
    case 174:
    case 175:
    case 176:
    case 177:
    case 178:
    case 179:
    case 180:
    case 181:
    case 182:
    case 183:
    case 184:
    case 185:
    case 186:
    case 187:
    case 188:
    case 189:
    case 190:
    case 191:
    case 192:
    case 193:
    case 194:
    case 195:
    case 196:
    case 197:
    case 198:
    case 199:
    case 200:
    case 201:
    case 202:
    case 203:
    case 204:
    case 205:
    case 206:
    case 207:
    case 208:
    case 209:
    case 210:
    case 211:
    case 212:
    case 213:
    case 214:
    case 215:
    case 216:
    case 217:
    case 218:
    case 219:
    case 220:
    case 221:
    case 222:
    case 225:
    case 226:
    case 232:
      return v4;
    case 46:
      LODWORD(v4) = sub_1403583C0(n916916417);
      break;
    case 47:
      LODWORD(v4) = sub_140358670(n916916417);
      break;
    case 48:
      v10 = *(_BYTE *)(n916916417 + 11) == 1;
      v11 = -1;
      v12 = *(_DWORD *)(n916916417 + 30);
      *(_QWORD *)Str1 = *(_QWORD *)(n916916417 + 23);
      v13 = *(_QWORD *)(n916916417 + 14);
      *(_DWORD *)&Str1[7] = v12;
      LODWORD(v4) = *(unsigned __int8 *)(n916916417 + 22);
      n0x6590_1 = -1;
      Str2[8] = *(_BYTE *)(n916916417 + 22);
      *(_QWORD *)Str2 = v13;
      if ( v10 )
      {
        LODWORD(v4) = *(unsigned __int8 *)(n916916417 + 13);
        n0x6590 = v4 | (*(unsigned __int8 *)(n916916417 + 12) << 8);
        if ( n0x6590 < 0x6590 )
        {
          v16 = n0x658F_30[(unsigned int)v4 | (*(unsigned __int8 *)(n916916417 + 12) << 8)];
          if ( *(_DWORD *)(v16 + 24) == 3 )
          {
            LODWORD(v4) = j_strcmp(Str1, (const char *)(v16 + 142));
            if ( !(_DWORD)v4 )
            {
              v33 = *(_BYTE *)(n916916417 + 10);
              n1217 = 1217;
              v32 = -30;
              LODWORD(v4) = sub_14048E280(n916916417, n0x6590, &n1217, 4);
              n0x6590_1 = n0x6590;
            }
          }
        }
      }
      if ( *(_BYTE *)(n916916417 + 10) == 1 )
      {
        v17 = *(_WORD *)(n916916417 + 34);
        v4 = sub_140291720(n916916417, Str2);
        v19 = v4;
        if ( v4 )
        {
          sub_140292460(v18, v4);
          if ( !j_strcmp(Str1, (const char *)(v19 + 47)) )
          {
            v11 = 0;
LABEL_21:
            strcpy_s((char *)(v19 + 11LL * v11 + 47), 0xBu, Str1);
            *(_BYTE *)(v11 + v19 + 1088) = 1;
            *(_BYTE *)(v11 + v19 + 1168) = v17;
            *(_DWORD *)(v19 + 4LL * v11 + 1508) = 0;
            if ( n0x6590_1 >= 0 )
            {
              *(_WORD *)(v19 + 2LL * v11 + 928) = n0x6590_1;
              ++*(_BYTE *)(v19 + 45);
            }
            LODWORD(v4) = sub_140292460(v20, v19);
          }
          else
          {
            for ( i = 1; (int)i < 80; ++i )
            {
              if ( *(_BYTE *)(i + v19 + 1088) == 1 )
              {
                LODWORD(v4) = j_strcmp((const char *)(v19 + 11LL * i + 47), Str1);
                if ( !(_DWORD)v4 )
                {
                  if ( n0x6590_1 >= 0 )
                  {
                    *(_BYTE *)(i + v19 + 1088) = 1;
                    *(_WORD *)(v19 + 2LL * i + 928) = n0x6590_1;
                    *(_BYTE *)(i + v19 + 1168) = v17;
                  }
                  LODWORD(v4) = sub_140292460(v26, v19);
                  v19 = 0;
                  goto LABEL_24;
                }
              }
              else
              {
                LODWORD(v4) = i;
                if ( (v11 & 0x80000000) == 0 )
                  LODWORD(v4) = v11;
                v11 = v4;
              }
            }
            if ( (v11 & 0x80000000) == 0 )
              goto LABEL_21;
            v19 = 0;
          }
        }
        else
        {
          v19 = 0;
        }
LABEL_24:
        if ( n0x6590_1 >= 0 && v19 )
        {
          v21 = *(_QWORD *)Str2;
          v22 = &n0x658F_30[n0x6590_1];
          *(_QWORD *)(*v22 + 704) = v19;
          *(_DWORD *)(*v22 + 724) = 0;
          *(_DWORD *)(*v22 + 700) = *(_DWORD *)v19;
          *(_DWORD *)(*v22 + 728) = 0;
          v23 = *v22;
          v24 = *(_DWORD *)&Str2[7];
          *(_QWORD *)(v23 + 712) = v21;
          *(_DWORD *)(v23 + 719) = v24;
          LODWORD(v4) = sub_1404B9180(v23, *v22);
        }
      }
      break;
    case 49:
      LODWORD(v4) = sub_140358A70(n916916417);
      break;
    case 51:
      LODWORD(v4) = sub_140358D70(n916916417);
      break;
    case 52:
      LODWORD(v4) = sub_140359120(n916916417);
      break;
    case 53:
      v4 = sub_140291720(n916916417, (const char *)(n916916417 + 10));
      if ( v4 )
        *(_DWORD *)(v4 + 1440) = *(_DWORD *)(n916916417 + 20);
      break;
    case 54:
      v4 = sub_140291720(n916916417, (const char *)(n916916417 + 10));
      v27 = v4;
      if ( v4 )
      {
        n80 = 0;
        *(_OWORD *)(v4 + 1448) = *(_OWORD *)(n916916417 + 19);
        *(_OWORD *)(v4 + 1464) = *(_OWORD *)(n916916417 + 35);
        *(_OWORD *)(v4 + 1480) = *(_OWORD *)(n916916417 + 51);
        *(_OWORD *)(v4 + 1492) = *(_OWORD *)(n916916417 + 63);
        do
        {
          if ( *(_BYTE *)(v27 + n80 + 1088) )
          {
            LODWORD(v4) = *(__int16 *)(v27 + 2 * n80 + 928);
            if ( *(__int16 *)(v27 + 2 * n80 + 928) >= 0 )
            {
              LOBYTE(v30) = 0;
              LODWORD(v4) = sub_1403EB490(
                              (int)&off_14433FE70,
                              v4,
                              2,
                              0,
                              v30,
                              0,
                              0,
                              0,
                              aS_17,            // "%s"
                              (unsigned __int8)n916916417 + 19);
            }
          }
          ++n80;
        }
        while ( n80 != 80 );
      }
      break;
    case 78:
      LODWORD(v4) = sub_1403593C0(n916916417);
      break;
    case 79:
      LODWORD(v4) = sub_1403595D0(n916916417);
      break;
    case 223:
      LODWORD(v4) = sub_1403598B0(n916916417);
      break;
    case 224:
      LODWORD(v4) = sub_140359B00(n916916417);
      break;
    case 227:
      LODWORD(v4) = sub_140359D20(n916916417);
      break;
    case 228:
      LODWORD(v4) = sub_14035A3B0(n916916417);
      break;
    case 229:
      LODWORD(v4) = sub_14035A7E0(n916916417);
      break;
    case 230:
      LODWORD(v4) = sub_14035A630(n916916417);
      break;
    case 231:
      LODWORD(v4) = sub_14035A930(n916916417);
      break;
    case 233:
      if ( *(_BYTE *)(n916916417 + 6) == 1 )
        LODWORD(v4) = sub_14035AA50(n916916417);
      break;
    default:
      LODWORD(v4) = v3;
      break;
  }
  return v4;
}
