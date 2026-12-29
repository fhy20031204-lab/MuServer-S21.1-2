// Source: ida_pseudo\GameServer_pseudo\shard_017.json key 0x1404a4230
int __fastcall sub_1404A4230(int a1)
{
  __int64 p_n0x658F; // rbp
  DWORD TickCount; // eax
  DWORD TickCount_1; // r15d
  __m128i si128; // xmm6
  int n82; // edx
  __int64 v6; // rax
  __int64 v7; // rcx
  __int64 v8; // rax
  __int64 n82_1; // rcx
  __int64 v10; // rcx
  unsigned int n3000; // edx
  __int64 v12; // rcx
  __int64 v13; // rax
  __int64 v14; // rcx
  __int64 v15; // rax
  __int64 v16; // rcx
  __int64 v17; // rax
  __int64 v18; // rcx
  __int64 v19; // rax
  __int64 v20; // rcx
  __int64 v21; // rax
  __int64 n3000_1; // rax
  __int64 v23; // rcx
  __int64 v24; // rax
  __int64 v25; // rcx
  _QWORD *v26; // rax
  __int64 v27; // rax
  __int64 v28; // rcx
  __int64 v29; // rax
  __int64 v30; // rcx
  __int64 v31; // rax
  __int64 v32; // rcx
  __int64 v33; // rax
  __int64 v34; // rcx
  __int64 v35; // rax
  __int64 v36; // rcx
  __int64 v37; // rax
  __int64 v38; // rcx
  __int64 v39; // rax
  __int64 v40; // rcx
  __int64 v41; // rax
  __int64 v42; // rcx
  __int64 v43; // rax
  __int64 v44; // rcx
  __int64 v45; // rax
  __int64 v46; // rcx
  __int64 v47; // rax
  __int64 v48; // rcx
  __int64 v49; // rax
  __int64 v50; // rcx
  __int64 v51; // rax
  __int64 v52; // rcx
  __int64 v53; // rax
  __int64 v54; // rcx
  __int64 v55; // rax
  __int64 v56; // rcx
  __int64 v57; // rax
  __int64 v58; // rcx
  __int64 v59; // rax
  __int64 v60; // rcx
  __int64 v61; // rax
  __int64 v62; // rcx
  __int64 v63; // rax
  __int64 v64; // rcx
  unsigned int n56; // r8d
  __int64 v66; // rcx
  __int64 v67; // rdx
  __int64 v68; // rdx
  __int64 v69; // rcx
  __int64 v70; // rdx
  __int64 v71; // rcx
  __int64 n56_1; // rax
  __int64 v73; // rdx
  __int64 v74; // rcx
  unsigned int n500; // edx
  __int64 v76; // rcx
  __int64 v77; // rax
  __int64 v78; // rcx
  __int64 v79; // rax
  __int64 v80; // rcx
  __int64 v81; // rax
  __int64 v82; // rcx
  __int64 v83; // rax
  __int64 n500_1; // rax
  __int64 v85; // rcx
  __int64 v86; // rax
  __int64 v87; // rbx
  __int64 v88; // rax
  unsigned __int64 n4; // r14
  int n50; // esi
  __int64 v91; // rbx
  __int64 v92; // rdi
  __int64 v93; // rax
  __int64 v94; // rax
  __int64 v95; // rax
  __int64 v96; // rax
  __int64 v97; // rax
  __int64 v98; // rbx
  __int64 v99; // rbx
  __int64 v100; // rbx
  __int64 v101; // rbx
  __int64 v102; // rbx
  __int64 v103; // rcx
  __int64 v104; // rbx
  DWORD v105; // eax
  __int64 v106; // rcx
  __int64 v107; // rcx
  unsigned int n100; // edx
  __int64 v109; // rcx
  __int64 v110; // rax
  __int64 v111; // rcx
  __int64 v112; // rax
  __int64 v113; // rcx
  __int64 v114; // rax
  __int64 v115; // rcx
  __int64 v116; // rax
  __int64 v117; // rcx
  __int64 v118; // rax
  __int64 v119; // rcx
  __int64 v120; // rax
  __int64 v121; // rcx
  __int64 v122; // rax
  __int64 v123; // rcx
  __int64 v124; // rax
  __int64 v125; // rcx
  __int64 v126; // rax
  __int64 n100_1; // rax
  __int64 v128; // rcx
  __int64 v129; // rax
  __int64 v130; // rax
  __int64 v131; // rax
  __int64 v132; // rax
  __int64 v133; // rax
  __int64 v134; // rax
  __int64 v135; // rax
  __int64 v136; // rax
  __int64 v137; // rax
  __int64 v138; // rax
  __int64 v139; // rax
  __int64 v140; // rax
  __int64 v141; // rax
  __int64 v142; // rax
  __int64 v143; // rax
  __int64 v144; // rax
  __int64 v145; // rax
  __int64 v146; // rax
  __int64 v147; // rax
  __int64 v148; // rax
  __int64 v149; // rax
  _DWORD *v150; // rax
  __int64 v151; // rax
  unsigned int n60; // edx
  __int64 v153; // rax
  __int64 v154; // rcx
  __int64 v155; // rax
  __int64 v156; // rcx
  __int64 v157; // rax
  __int64 v158; // rcx
  __int64 v159; // rax
  __int64 v160; // rcx
  __int64 v161; // rax
  __int64 v162; // rcx
  __int64 v163; // rax
  __int64 v164; // rcx
  __int64 v165; // rax
  __int64 v166; // rcx
  __int64 v167; // rax
  __int64 v168; // rcx
  __int64 v169; // rax
  __int64 v170; // rcx
  __int64 v171; // rax
  __int64 v172; // rcx
  __int64 v173; // rax
  __int64 v174; // rcx
  __int64 v175; // rax
  __int64 v176; // rcx
  __int64 v177; // rax
  __int64 v178; // rcx
  __int64 v179; // rax
  __int64 v180; // rcx
  __int64 n60_2; // rax
  __int64 v182; // rcx
  __int64 v183; // rax
  unsigned int n60_1; // edx
  __int64 v185; // rax
  __int64 v186; // rcx
  __int64 v187; // rax
  __int64 v188; // rcx
  __int64 v189; // rax
  __int64 v190; // rcx
  __int64 v191; // rax
  __int64 v192; // rcx
  __int64 v193; // rax
  __int64 v194; // rcx
  __int64 v195; // rax
  __int64 v196; // rcx
  __int64 v197; // rax
  __int64 v198; // rcx
  __int64 v199; // rax
  __int64 v200; // rcx
  __int64 v201; // rax
  __int64 v202; // rcx
  __int64 v203; // rax
  __int64 v204; // rcx
  __int64 v205; // rax
  __int64 v206; // rcx
  __int64 v207; // rax
  __int64 v208; // rcx
  __int64 v209; // rax
  __int64 v210; // rcx
  __int64 v211; // rax
  __int64 v212; // rcx
  __int64 n60_3; // rax
  __int64 v214; // rcx
  __int64 v215; // rax
  __int64 v216; // rax
  __int64 v217; // rcx
  _DWORD *v218; // rax
  __int64 v219; // r14
  __int64 v220; // rbx
  __int64 v221; // rcx
  __int64 v222; // rbx
  DWORD v223; // eax
  __int64 v224; // rax
  __int64 v225; // rcx
  _BYTE *v226; // rax
  __int64 v227; // rbx
  __int64 v228; // rdi
  _QWORD *v229; // rsi
  _QWORD *v230; // rbx
  void *v231; // rcx
  __int64 v232; // rcx
  __int64 v233; // rax
  __int64 v234; // rcx
  __int64 v235; // rbx
  __int64 v236; // rax
  __int64 v237; // rcx
  __int64 v238; // rcx
  __int64 v239; // rdi
  _QWORD *v240; // rsi
  _QWORD *v241; // rbx
  void *v242; // rcx
  __int64 v243; // rdi
  unsigned __int64 i; // rsi
  __int64 v245; // rbx
  __int64 v246; // rax
  unsigned int n3; // r8d
  __int64 v248; // rdx
  __int64 v249; // rcx
  __int64 v250; // rax
  __int64 v251; // rbx

  p_n0x658F = n0x658F_30[a1];
  TickCount = GetTickCount();
  *(_WORD *)(p_n0x658F + 30) = -1;
  *(_DWORD *)(p_n0x658F + 4040) = TickCount;
  *(_DWORD *)(p_n0x658F + 84) = 0;
  TickCount_1 = TickCount;
  *(_DWORD *)(p_n0x658F + 32) = 1;
  *(_QWORD *)(p_n0x658F + 112) = 0;
  *(_WORD *)(p_n0x658F + 120) = -1;
  *(_DWORD *)(p_n0x658F + 124) = 0;
  *(_BYTE *)(p_n0x658F + 130) = 0;
  *(_DWORD *)(p_n0x658F + 4044) = 0;
  *(_QWORD *)(p_n0x658F + 142) = 0;
  *(_WORD *)(p_n0x658F + 150) = 0;
  *(_BYTE *)(p_n0x658F + 152) = 0;
  *(_QWORD *)(p_n0x658F + 16) = -1;
  *(_WORD *)(p_n0x658F + 184) = 0;
  *(_QWORD *)(p_n0x658F + 188) = 0;
  *(_QWORD *)(p_n0x658F + 216) = 0;
  *(_QWORD *)(p_n0x658F + 224) = 0;
  *(_QWORD *)(p_n0x658F + 232) = 0;
  *(_QWORD *)(p_n0x658F + 240) = 0;
  *(_QWORD *)(p_n0x658F + 248) = 0;
  *(_QWORD *)(p_n0x658F + 280) = 0;
  *(_QWORD *)(p_n0x658F + 288) = 0;
  *(_QWORD *)(p_n0x658F + 296) = 0;
  *(_QWORD *)(p_n0x658F + 304) = 0;
  *(_QWORD *)(p_n0x658F + 312) = 0;
  *(_QWORD *)(p_n0x658F + 256) = 0;
  *(_QWORD *)(p_n0x658F + 360) = 0;
  *(_QWORD *)(p_n0x658F + 264) = 0;
  *(_QWORD *)(p_n0x658F + 320) = 0;
  *(_DWORD *)(p_n0x658F + 328) = 0;
  *(_QWORD *)(p_n0x658F + 368) = 0;
  *(_DWORD *)(p_n0x658F + 376) = 0;
  *(_WORD *)(p_n0x658F + 272) = 0;
  *(_BYTE *)(p_n0x658F + 274) = 0;
  *(_DWORD *)(p_n0x658F + 276) = 0;
  *(_QWORD *)(p_n0x658F + 340) = 0;
  *(_QWORD *)(p_n0x658F + 348) = TickCount;
  *(_QWORD *)(p_n0x658F + 386) = 0;
  *(_DWORD *)(p_n0x658F + 382) = 0;
  *(_WORD *)(p_n0x658F + 380) = 0;
  *(_BYTE *)(p_n0x658F + 356) = 0;
  *(_WORD *)(p_n0x658F + 358) = 0;
  *(_QWORD *)(p_n0x658F + 396) = 0;
  *(_BYTE *)(p_n0x658F + 404) = 0;
  *(_QWORD *)(p_n0x658F + 516) = 0;
  *(_DWORD *)(p_n0x658F + 524) = 0;
  *(_DWORD *)(p_n0x658F + 540) = 0;
  *(_WORD *)(p_n0x658F + 544) = 0;
  *(_DWORD *)(p_n0x658F + 562) = 0;
  *(_WORD *)(p_n0x658F + 566) = 0;
  *(_DWORD *)(p_n0x658F + 568) = 0;
  *(_DWORD *)(p_n0x658F + 576) = -1;
  *(_QWORD *)(p_n0x658F + 584) = 0;
  *(_BYTE *)(p_n0x658F + 604) = 0;
  *(_QWORD *)(p_n0x658F + 608) = 0;
  *(_DWORD *)(p_n0x658F + 616) = 0;
  *(_BYTE *)(p_n0x658F + 620) = 0;
  *(_DWORD *)(p_n0x658F + 624) = -1;
  *(_BYTE *)(p_n0x658F + 628) = 0;
  *(_QWORD *)(p_n0x658F + 632) = 0;
  *(_BYTE *)(p_n0x658F + 640) = 0;
  *(_QWORD *)(p_n0x658F + 644) = -1;
  *(_QWORD *)(p_n0x658F + 652) = -1;
  *(_DWORD *)(p_n0x658F + 660) = -1;
  *(_OWORD *)(p_n0x658F + 664) = 0;
  *(_QWORD *)(p_n0x658F + 680) = 0;
  *(_QWORD *)(p_n0x658F + 712) = 0;
  *(_WORD *)(p_n0x658F + 720) = 0;
  *(_BYTE *)(p_n0x658F + 722) = 0;
  *(_DWORD *)(p_n0x658F + 688) = 0;
  si128 = _mm_load_si128(xmmword_14083FD90);
  n82 = 0;
  *(_QWORD *)(p_n0x658F + 692) = -1;
  *(_BYTE *)(p_n0x658F + 2229) = 1;
  *(_DWORD *)(p_n0x658F + 700) = 0;
  *(_QWORD *)(p_n0x658F + 704) = 0;
  *(_DWORD *)(p_n0x658F + 724) = -1;
  *(_DWORD *)(p_n0x658F + 728) = 0;
  *(_DWORD *)(p_n0x658F + 732) = -1;
  *(_QWORD *)(p_n0x658F + 780) = -1;
  *(_QWORD *)(p_n0x658F + 788) = -1;
  *(_DWORD *)(p_n0x658F + 796) = -1;
  *(_DWORD *)(p_n0x658F + 800) = 0;
  *(_DWORD *)(p_n0x658F + 806) = -65536;
  *(_DWORD *)(p_n0x658F + 936) = 0;
  *(_WORD *)(p_n0x658F + 988) = 0;
  *(_DWORD *)(p_n0x658F + 1016) = 0;
  *(_WORD *)(p_n0x658F + 1020) = 0;
  *(_DWORD *)(p_n0x658F + 1024) = 0;
  *(_DWORD *)(p_n0x658F + 1028) = 1703936000;
  *(_BYTE *)(p_n0x658F + 1032) = 0;
  *(__m128i *)(p_n0x658F + 1034) = si128;
  *(_DWORD *)(p_n0x658F + 1050) = _mm_cvtsi128_si32(si128);
  *(_OWORD *)(p_n0x658F + 1054) = 0;
  *(_DWORD *)(p_n0x658F + 1070) = 0;
  *(_WORD *)(p_n0x658F + 1074) = 0;
  *(_BYTE *)(p_n0x658F + 1076) = 0;
  do
  {
    v6 = *(_QWORD *)(p_n0x658F + 1000);
    v7 = 32LL * (unsigned int)n82;
    *(_BYTE *)(v7 + v6 + 8) = 0;
    *(_DWORD *)(v7 + v6 + 10) = -1;
    *(_BYTE *)(v7 + v6 + 14) = -1;
    *(_QWORD *)(v7 + v6 + 20) = 0;
    *(_WORD *)(v7 + v6 + 16) = -1;
    v8 = *(_QWORD *)(p_n0x658F + 1000);
    n82_1 = (unsigned int)n82;
    n82 += 2;
    v10 = 32 * (n82_1 + 1);
    *(_BYTE *)(v10 + v8 + 8) = 0;
    *(_DWORD *)(v10 + v8 + 10) = -1;
    *(_BYTE *)(v10 + v8 + 14) = -1;
    *(_QWORD *)(v10 + v8 + 20) = 0;
    *(_WORD *)(v10 + v8 + 16) = -1;
  }
  while ( n82 < 82 );
  if ( *(_QWORD *)(p_n0x658F + 1008) )
  {
    n3000 = 0;
    do
    {
      v12 = 3LL * n3000;
      v13 = *(_QWORD *)(p_n0x658F + 1008);
      *(_BYTE *)(v12 + v13) = -1;
      *(_WORD *)(v12 + v13 + 1) = -1;
      v14 = 3 * (n3000 + 1LL);
      v15 = *(_QWORD *)(p_n0x658F + 1008);
      *(_BYTE *)(v14 + v15) = -1;
      *(_WORD *)(v14 + v15 + 1) = -1;
      v16 = 3 * (n3000 + 2LL);
      v17 = *(_QWORD *)(p_n0x658F + 1008);
      *(_BYTE *)(v16 + v17) = -1;
      *(_WORD *)(v16 + v17 + 1) = -1;
      v18 = 3 * (n3000 + 3LL);
      v19 = *(_QWORD *)(p_n0x658F + 1008);
      *(_BYTE *)(v18 + v19) = -1;
      *(_WORD *)(v18 + v19 + 1) = -1;
      v20 = 3 * (n3000 + 4LL);
      v21 = *(_QWORD *)(p_n0x658F + 1008);
      *(_BYTE *)(v20 + v21) = -1;
      *(_WORD *)(v20 + v21 + 1) = -1;
      n3000_1 = n3000;
      n3000 += 6;
      v23 = 3 * (n3000_1 + 5);
      v24 = *(_QWORD *)(p_n0x658F + 1008);
      *(_BYTE *)(v23 + v24) = -1;
      *(_WORD *)(v23 + v24 + 1) = -1;
    }
    while ( (int)n3000 < 3000 );
  }
  *(_OWORD *)(p_n0x658F + 1077) = 0;
  *(_QWORD *)(p_n0x658F + 1093) = 0;
  *(_WORD *)(p_n0x658F + 1101) = 0;
  *(_BYTE *)(p_n0x658F + 1103) = 0;
  *(_DWORD *)(p_n0x658F + 1104) = 0;
  *(_WORD *)(p_n0x658F + 1108) = 0;
  *(_BYTE *)(p_n0x658F + 1110) = 0;
  sub_1404A9980(p_n0x658F);
  sub_1403C4BF0(p_n0x658F);
  *(_DWORD *)(p_n0x658F + 1164) &= 0xFFFF0000;
  *(_DWORD *)(p_n0x658F + 1168) = 0;
  sub_1404A69D0(p_n0x658F);
  *(_DWORD *)(p_n0x658F + 1208) = 0;
  *(_BYTE *)(p_n0x658F + 1212) = 0;
  *(_BYTE *)(p_n0x658F + 1232) = 0;
  *(_WORD *)(p_n0x658F + 1234) = 0;
  *(_BYTE *)(p_n0x658F + 1236) = -1;
  *(_QWORD *)(p_n0x658F + 1240) = 0;
  *(_QWORD *)(p_n0x658F + 1264) = 0;
  *(_QWORD *)(p_n0x658F + 1272) = 0;
  *(_BYTE *)(p_n0x658F + 1280) = 0;
  *(_DWORD *)(p_n0x658F + 1284) = 0;
  *(_QWORD *)(p_n0x658F + 1304) = 0;
  *(_QWORD *)(p_n0x658F + 1312) = 0;
  *(_QWORD *)(p_n0x658F + 1368) = 3;
  *(_QWORD *)(p_n0x658F + 1376) = -1;
  *(_DWORD *)(p_n0x658F + 1384) = -1;
  *(_BYTE *)(p_n0x658F + 1388) = 0;
  *(_DWORD *)(p_n0x658F + 1392) = 0;
  *(_OWORD *)(p_n0x658F + 1400) = 0;
  *(_OWORD *)(p_n0x658F + 1416) = 0;
  *(_OWORD *)(p_n0x658F + 1429) = 0;
  *(_QWORD *)(p_n0x658F + 1452) = 0;
  *(_WORD *)(p_n0x658F + 1460) = 0;
  j_memset((void *)(p_n0x658F + 1496), 0, 0x12Cu);
  *(_DWORD *)(p_n0x658F + 1396) = 0;
  *(_BYTE *)(p_n0x658F + 1445) = 0;
  *(_DWORD *)(p_n0x658F + 1448) = -1;
  *(_QWORD *)(p_n0x658F + 1464) = 0;
  *(_DWORD *)(p_n0x658F + 1472) = TickCount_1;
  *(_BYTE *)(p_n0x658F + 1476) = 0;
  *(_QWORD *)(p_n0x658F + 1480) = 0;
  *(_QWORD *)(p_n0x658F + 1488) = 0;
  *(_DWORD *)(p_n0x658F + 1796) = 0;
  *(_BYTE *)(p_n0x658F + 1800) = 0;
  *(_BYTE *)(p_n0x658F + 1802) = 0;
  *(_WORD *)(p_n0x658F + 1804) = 0;
  *(_QWORD *)(p_n0x658F + 1808) = 0;
  *(__m128i *)(p_n0x658F + 1816) = si128;
  *(__m128i *)(p_n0x658F + 1832) = si128;
  *(__m128i *)(p_n0x658F + 1848) = si128;
  *(_WORD *)(p_n0x658F + 1864) = -1;
  *(_BYTE *)(p_n0x658F + 1866) = 0;
  *(_DWORD *)(p_n0x658F + 1868) = 0;
  *(_DWORD *)(p_n0x658F + 548) = TickCount_1;
  *(_DWORD *)(p_n0x658F + 552) = TickCount_1;
  *(_DWORD *)(p_n0x658F + 556) = TickCount_1;
  *(_WORD *)(p_n0x658F + 1872) = 0;
  *(_BYTE *)(p_n0x658F + 1874) = 0;
  *(_QWORD *)(p_n0x658F + 1876) = 0;
  *(_DWORD *)(p_n0x658F + 1884) = 0;
  *(_WORD *)(p_n0x658F + 1888) = 0;
  *(_QWORD *)(p_n0x658F + 1892) = 0;
  *(_DWORD *)(p_n0x658F + 1900) = -1;
  *(_DWORD *)(p_n0x658F + 1912) = -1;
  *(_QWORD *)(p_n0x658F + 1916) = 0;
  *(_QWORD *)(p_n0x658F + 1924) = 0;
  *(_QWORD *)(p_n0x658F + 1932) = 0;
  *(_QWORD *)(p_n0x658F + 1940) = 0;
  *(_BYTE *)(p_n0x658F + 2352) = 0;
  v25 = *(_QWORD *)(p_n0x658F + 2344);
  if ( v25 )
  {
    *(_DWORD *)v25 = 0xFFFF;
    *(_BYTE *)(v25 + 4) = 0;
  }
  *(_BYTE *)(p_n0x658F + 2368) = 0;
  v26 = *(_QWORD **)(p_n0x658F + 2360);
  if ( v26 )
  {
    if ( *v26 != v26[1] )
      v26[1] = *v26;
    v27 = *(_QWORD *)(p_n0x658F + 2360);
    v28 = *(_QWORD *)(v27 + 24);
    if ( v28 != *(_QWORD *)(v27 + 32) )
      *(_QWORD *)(v27 + 32) = v28;
    v29 = *(_QWORD *)(p_n0x658F + 2360);
    v30 = *(_QWORD *)(v29 + 48);
    if ( v30 != *(_QWORD *)(v29 + 56) )
      *(_QWORD *)(v29 + 56) = v30;
    v31 = *(_QWORD *)(p_n0x658F + 2360);
    v32 = *(_QWORD *)(v31 + 72);
    if ( v32 != *(_QWORD *)(v31 + 80) )
      *(_QWORD *)(v31 + 80) = v32;
    v33 = *(_QWORD *)(p_n0x658F + 2360);
    v34 = *(_QWORD *)(v33 + 96);
    if ( v34 != *(_QWORD *)(v33 + 104) )
      *(_QWORD *)(v33 + 104) = v34;
    v35 = *(_QWORD *)(p_n0x658F + 2360);
    v36 = *(_QWORD *)(v35 + 120);
    if ( v36 != *(_QWORD *)(v35 + 128) )
      *(_QWORD *)(v35 + 128) = v36;
    v37 = *(_QWORD *)(p_n0x658F + 2360);
    v38 = *(_QWORD *)(v37 + 144);
    if ( v38 != *(_QWORD *)(v37 + 152) )
      *(_QWORD *)(v37 + 152) = v38;
    v39 = *(_QWORD *)(p_n0x658F + 2360);
    v40 = *(_QWORD *)(v39 + 168);
    if ( v40 != *(_QWORD *)(v39 + 176) )
      *(_QWORD *)(v39 + 176) = v40;
    v41 = *(_QWORD *)(p_n0x658F + 2360);
    v42 = *(_QWORD *)(v41 + 192);
    if ( v42 != *(_QWORD *)(v41 + 200) )
      *(_QWORD *)(v41 + 200) = v42;
    v43 = *(_QWORD *)(p_n0x658F + 2360);
    v44 = *(_QWORD *)(v43 + 216);
    if ( v44 != *(_QWORD *)(v43 + 224) )
      *(_QWORD *)(v43 + 224) = v44;
    v45 = *(_QWORD *)(p_n0x658F + 2360);
    v46 = *(_QWORD *)(v45 + 240);
    if ( v46 != *(_QWORD *)(v45 + 248) )
      *(_QWORD *)(v45 + 248) = v46;
    v47 = *(_QWORD *)(p_n0x658F + 2360);
    v48 = *(_QWORD *)(v47 + 264);
    if ( v48 != *(_QWORD *)(v47 + 272) )
      *(_QWORD *)(v47 + 272) = v48;
    v49 = *(_QWORD *)(p_n0x658F + 2360);
    v50 = *(_QWORD *)(v49 + 288);
    if ( v50 != *(_QWORD *)(v49 + 296) )
      *(_QWORD *)(v49 + 296) = v50;
    v51 = *(_QWORD *)(p_n0x658F + 2360);
    v52 = *(_QWORD *)(v51 + 312);
    if ( v52 != *(_QWORD *)(v51 + 320) )
      *(_QWORD *)(v51 + 320) = v52;
    v53 = *(_QWORD *)(p_n0x658F + 2360);
    v54 = *(_QWORD *)(v53 + 336);
    if ( v54 != *(_QWORD *)(v53 + 344) )
      *(_QWORD *)(v53 + 344) = v54;
    v55 = *(_QWORD *)(p_n0x658F + 2360);
    v56 = *(_QWORD *)(v55 + 360);
    if ( v56 != *(_QWORD *)(v55 + 368) )
      *(_QWORD *)(v55 + 368) = v56;
    v57 = *(_QWORD *)(p_n0x658F + 2360);
    v58 = *(_QWORD *)(v57 + 384);
    if ( v58 != *(_QWORD *)(v57 + 392) )
      *(_QWORD *)(v57 + 392) = v58;
    v59 = *(_QWORD *)(p_n0x658F + 2360);
    v60 = *(_QWORD *)(v59 + 408);
    if ( v60 != *(_QWORD *)(v59 + 416) )
      *(_QWORD *)(v59 + 416) = v60;
    v61 = *(_QWORD *)(p_n0x658F + 2360);
    v62 = *(_QWORD *)(v61 + 432);
    if ( v62 != *(_QWORD *)(v61 + 440) )
      *(_QWORD *)(v61 + 440) = v62;
    v63 = *(_QWORD *)(p_n0x658F + 2360);
    v64 = *(_QWORD *)(v63 + 456);
    if ( v64 != *(_QWORD *)(v63 + 464) )
      *(_QWORD *)(v63 + 464) = v64;
  }
  n56 = 0;
  do
  {
    v66 = *(_QWORD *)(p_n0x658F + 1960);
    v67 = 5LL * n56;
    *(_DWORD *)(v66 + 8 * v67 + 8) = 0xFFFF;
    *(_WORD *)(v66 + 8 * v67 + 12) = 0;
    *(_BYTE *)(v66 + 8 * v67 + 14) = 0;
    *(_QWORD *)(v66 + 8 * v67 + 15) = 0;
    *(_QWORD *)(v66 + 8 * v67 + 23) = 0;
    *(_DWORD *)(v66 + 8 * v67 + 31) = 0;
    *(_WORD *)(v66 + 8 * v67 + 35) = -256;
    *(_BYTE *)(v66 + 8 * v67 + 37) = -1;
    v68 = 5 * (n56 + 1LL);
    v69 = *(_QWORD *)(p_n0x658F + 1960);
    *(_DWORD *)(v69 + 8 * v68 + 8) = 0xFFFF;
    *(_WORD *)(v69 + 8 * v68 + 12) = 0;
    *(_BYTE *)(v69 + 8 * v68 + 14) = 0;
    *(_QWORD *)(v69 + 8 * v68 + 15) = 0;
    *(_QWORD *)(v69 + 8 * v68 + 23) = 0;
    *(_DWORD *)(v69 + 8 * v68 + 31) = 0;
    *(_WORD *)(v69 + 8 * v68 + 35) = -256;
    *(_BYTE *)(v69 + 8 * v68 + 37) = -1;
    v70 = 5 * (n56 + 2LL);
    v71 = *(_QWORD *)(p_n0x658F + 1960);
    n56_1 = n56;
    n56 += 4;
    *(_DWORD *)(v71 + 8 * v70 + 8) = 0xFFFF;
    *(_WORD *)(v71 + 8 * v70 + 12) = 0;
    *(_BYTE *)(v71 + 8 * v70 + 14) = 0;
    *(_QWORD *)(v71 + 8 * v70 + 15) = 0;
    *(_QWORD *)(v71 + 8 * v70 + 23) = 0;
    *(_DWORD *)(v71 + 8 * v70 + 31) = 0;
    *(_WORD *)(v71 + 8 * v70 + 35) = -256;
    *(_BYTE *)(v71 + 8 * v70 + 37) = -1;
    v73 = 5 * (n56_1 + 3);
    v74 = *(_QWORD *)(p_n0x658F + 1960);
    *(_DWORD *)(v74 + 8 * v73 + 8) = 0xFFFF;
    *(_WORD *)(v74 + 8 * v73 + 12) = 0;
    *(_BYTE *)(v74 + 8 * v73 + 14) = 0;
    *(_QWORD *)(v74 + 8 * v73 + 15) = 0;
    *(_QWORD *)(v74 + 8 * v73 + 23) = 0;
    *(_DWORD *)(v74 + 8 * v73 + 31) = 0;
    *(_WORD *)(v74 + 8 * v73 + 35) = -256;
    *(_BYTE *)(v74 + 8 * v73 + 37) = -1;
  }
  while ( (int)n56 < 56 );
  n500 = 0;
  do
  {
    v76 = 3LL * n500;
    v77 = *(_QWORD *)(p_n0x658F + 1968);
    *(_BYTE *)(v76 + v77) = -1;
    *(_WORD *)(v76 + v77 + 1) = -1;
    v78 = 3 * (n500 + 1LL);
    v79 = *(_QWORD *)(p_n0x658F + 1968);
    *(_BYTE *)(v78 + v79) = -1;
    *(_WORD *)(v78 + v79 + 1) = -1;
    v80 = 3 * (n500 + 2LL);
    v81 = *(_QWORD *)(p_n0x658F + 1968);
    *(_BYTE *)(v80 + v81) = -1;
    *(_WORD *)(v80 + v81 + 1) = -1;
    v82 = 3 * (n500 + 3LL);
    v83 = *(_QWORD *)(p_n0x658F + 1968);
    *(_BYTE *)(v82 + v83) = -1;
    *(_WORD *)(v82 + v83 + 1) = -1;
    n500_1 = n500;
    n500 += 5;
    v85 = 3 * (n500_1 + 4);
    v86 = *(_QWORD *)(p_n0x658F + 1968);
    *(_BYTE *)(v85 + v86) = -1;
    *(_WORD *)(v85 + v86 + 1) = -1;
  }
  while ( (int)n500 < 500 );
  *(_DWORD *)(p_n0x658F + 2000) = 0;
  *(_DWORD *)(p_n0x658F + 2008) = 0;
  *(_DWORD *)(p_n0x658F + 2068) = 0;
  *(_QWORD *)(p_n0x658F + 2088) = 0;
  *(_QWORD *)(p_n0x658F + 2056) = 0;
  *(_WORD *)(p_n0x658F + 2064) = 0;
  *(_BYTE *)(p_n0x658F + 2066) = 0;
  *(_OWORD *)(p_n0x658F + 2072) = 0;
  *(_OWORD *)(p_n0x658F + 2096) = 0;
  *(_QWORD *)(p_n0x658F + 2112) = 0;
  *(_DWORD *)(p_n0x658F + 2120) = -1;
  *(_DWORD *)(p_n0x658F + 2124) = 0;
  *(_DWORD *)(p_n0x658F + 2128) = -1;
  *(_QWORD *)(p_n0x658F + 2132) = 0;
  *(_QWORD *)(p_n0x658F + 2140) = 0;
  *(_DWORD *)(p_n0x658F + 2148) = 0;
  *(_BYTE *)(p_n0x658F + 2152) = 0;
  *(_DWORD *)(p_n0x658F + 5268) = n0x12B % 20;
  *(_DWORD *)(p_n0x658F + 2156) = -1;
  *(_DWORD *)(p_n0x658F + 2160) = 0;
  *(_BYTE *)(p_n0x658F + 2164) = 0;
  *(_OWORD *)(p_n0x658F + 2168) = 0;
  *(_DWORD *)(p_n0x658F + 2184) = 0;
  *(_QWORD *)(p_n0x658F + 2188) = 0;
  *(_QWORD *)(p_n0x658F + 2196) = 0;
  *(_QWORD *)(p_n0x658F + 2204) = 0;
  *(_QWORD *)(p_n0x658F + 2212) = 0;
  *(_QWORD *)(p_n0x658F + 2220) = 0;
  *(_DWORD *)(p_n0x658F + 2296) = TickCount_1;
  *(_QWORD *)(p_n0x658F + 2300) = 0;
  *(_QWORD *)(p_n0x658F + 2308) = 0;
  *(_DWORD *)(p_n0x658F + 2316) = TickCount_1;
  *(_QWORD *)(p_n0x658F + 2320) = 0;
  *(_QWORD *)(p_n0x658F + 2328) = 0;
  *(_DWORD *)(p_n0x658F + 2336) = -1;
  *(_QWORD *)(p_n0x658F + 2372) = 0;
  *(_QWORD *)(p_n0x658F + 2380) = 0;
  *(_QWORD *)(p_n0x658F + 2388) = 0;
  j_memset((void *)(p_n0x658F + 2436), 0, 0x170u);
  sub_1404A79C0((unsigned int *)p_n0x658F);
  *(_QWORD *)(p_n0x658F + 3184) = 0;
  *(_QWORD *)(p_n0x658F + 3192) = 0;
  *(_QWORD *)(p_n0x658F + 3400) = 0;
  *(_QWORD *)(p_n0x658F + 3408) = 0;
  *(_QWORD *)(p_n0x658F + 3416) = 0;
  *(_QWORD *)(p_n0x658F + 3424) = 0;
  *(_BYTE *)(p_n0x658F + 3432) = 0;
  *(_WORD *)(p_n0x658F + 3448) = 0;
  *(_DWORD *)(p_n0x658F + 3452) = -1;
  *(_BYTE *)(p_n0x658F + 3456) = 0;
  *(_QWORD *)(p_n0x658F + 3460) = 0;
  *(_QWORD *)(p_n0x658F + 3468) = 0;
  *(_QWORD *)(p_n0x658F + 3476) = 0;
  *(_QWORD *)(p_n0x658F + 3484) = 0;
  *(_QWORD *)(p_n0x658F + 3492) = 0;
  *(_QWORD *)(p_n0x658F + 3500) = 0;
  *(_QWORD *)(p_n0x658F + 3508) = 0;
  *(_QWORD *)(p_n0x658F + 3516) = 0;
  *(_QWORD *)(p_n0x658F + 3524) = 0;
  *(_QWORD *)(p_n0x658F + 3532) = 0;
  *(_QWORD *)(p_n0x658F + 3540) = 0;
  *(_QWORD *)(p_n0x658F + 3548) = 0;
  *(_QWORD *)(p_n0x658F + 3592) = -1;
  *(_QWORD *)(p_n0x658F + 3600) = -1;
  *(_QWORD *)(p_n0x658F + 3608) = -1;
  *(_QWORD *)(p_n0x658F + 3616) = -1;
  *(_QWORD *)(p_n0x658F + 3624) = -1;
  *(_QWORD *)(p_n0x658F + 3632) = -1;
  *(_QWORD *)(p_n0x658F + 3640) = -1;
  *(_QWORD *)(p_n0x658F + 3648) = -1;
  *(_QWORD *)(p_n0x658F + 3656) = -1;
  *(_QWORD *)(p_n0x658F + 3664) = -1;
  *(_QWORD *)(p_n0x658F + 3672) = -1;
  *(_QWORD *)(p_n0x658F + 3680) = -1;
  *(_QWORD *)(p_n0x658F + 3688) = -1;
  *(_QWORD *)(p_n0x658F + 3696) = -1;
  *(_QWORD *)(p_n0x658F + 3704) = -1;
  *(_QWORD *)(p_n0x658F + 3712) = -1;
  *(_QWORD *)(p_n0x658F + 3720) = -1;
  *(_QWORD *)(p_n0x658F + 3728) = -1;
  *(_QWORD *)(p_n0x658F + 3736) = -1;
  *(_QWORD *)(p_n0x658F + 3744) = -1;
  *(_QWORD *)(p_n0x658F + 3556) = 0;
  *(_QWORD *)(p_n0x658F + 3564) = 0;
  *(_DWORD *)(p_n0x658F + 3572) = 0;
  *(_DWORD *)(p_n0x658F + 3576) = -1;
  *(_DWORD *)(p_n0x658F + 3580) = 0;
  *(_QWORD *)(p_n0x658F + 3752) = 0;
  *(_QWORD *)(p_n0x658F + 3760) = 0;
  v87 = *(_QWORD *)(p_n0x658F + 5480);
  if ( v87 )
  {
    EnterCriticalSection((LPCRITICAL_SECTION)(v87 + 56));
    if ( *(_QWORD *)v87 != *(_QWORD *)(v87 + 8) )
      *(_QWORD *)(v87 + 8) = *(_QWORD *)v87;
    v88 = *(_QWORD *)(v87 + 24);
    if ( v88 != *(_QWORD *)(v87 + 32) )
      *(_QWORD *)(v87 + 32) = v88;
    if ( v87 != -48 )
      LeaveCriticalSection((LPCRITICAL_SECTION)(v87 + 56));
  }
  *(_QWORD *)(p_n0x658F + 1344) = -1;
  *(_DWORD *)(p_n0x658F + 3888) = -1;
  n4 = 0;
  *(_BYTE *)(p_n0x658F + 3892) = 0;
  *(_QWORD *)(p_n0x658F + 3893) = 0;
  *(_WORD *)(p_n0x658F + 3901) = 0;
  *(_BYTE *)(p_n0x658F + 3903) = 0;
  *(_DWORD *)(p_n0x658F + 1360) = 0xFFFFFF;
  *(_QWORD *)(p_n0x658F + 1352) = -1;
  do
  {
    if ( *(_QWORD *)(p_n0x658F + 8 * n4 + 3920) )
    {
      n50 = 0;
      do
      {
        v91 = *(_QWORD *)(p_n0x658F + 8 * n4 + 3920);
        v92 = 352LL * (unsigned int)n50;
        *(_WORD *)(v92 + v91) = 0;
        *(_DWORD *)(v92 + v91 + 4) = -1;
        sub_140378DE0(v92 + v91 + 8);
        ++n50;
        *(_QWORD *)(v92 + v91 + 320) = 0;
        *(_BYTE *)(v92 + v91 + 328) = 0;
        *(_QWORD *)(v92 + v91 + 336) = 0;
        *(_QWORD *)(v92 + v91 + 344) = 0;
      }
      while ( n50 < 50 );
    }
    ++n4;
  }
  while ( n4 < 4 );
  *(_WORD *)(p_n0x658F + 3912) = 0;
  *(_WORD *)(p_n0x658F + 3952) = 0;
  *(_BYTE *)(p_n0x658F + 3954) = 0;
  *(_BYTE *)(p_n0x658F + 3984) = 0;
  *(_QWORD *)(p_n0x658F + 3988) = -1;
  *(_DWORD *)(p_n0x658F + 3996) = -1;
  v93 = *(_QWORD *)(p_n0x658F + 3960);
  if ( v93 )
  {
    *(_BYTE *)v93 = -1;
    *(_DWORD *)(v93 + 4) = 0;
    v94 = *(_QWORD *)(p_n0x658F + 3960);
    *(_BYTE *)(v94 + 8) = -1;
    *(_DWORD *)(v94 + 12) = 0;
    v95 = *(_QWORD *)(p_n0x658F + 3960);
    *(_BYTE *)(v95 + 16) = -1;
    *(_DWORD *)(v95 + 20) = 0;
    v96 = *(_QWORD *)(p_n0x658F + 3960);
    *(_BYTE *)(v96 + 24) = -1;
    *(_DWORD *)(v96 + 28) = 0;
    v97 = *(_QWORD *)(p_n0x658F + 3960);
    *(_BYTE *)(v97 + 32) = -1;
    *(_DWORD *)(v97 + 36) = 0;
  }
  v98 = *(_QWORD *)(p_n0x658F + 3968);
  if ( v98 )
  {
    *(_WORD *)v98 = 0;
    *(_DWORD *)(v98 + 4) = 0;
    *(_QWORD *)(v98 + 8) = 0;
    sub_140378DE0(v98 + 16);
    *(_DWORD *)(v98 + 328) = -1;
    *(_DWORD *)(v98 + 332) = 0;
    v99 = *(_QWORD *)(p_n0x658F + 3968);
    *(_WORD *)(v99 + 336) = 0;
    *(_DWORD *)(v99 + 340) = 0;
    *(_QWORD *)(v99 + 344) = 0;
    sub_140378DE0(v99 + 352);
    *(_DWORD *)(v99 + 664) = -1;
    *(_DWORD *)(v99 + 668) = 0;
    v100 = *(_QWORD *)(p_n0x658F + 3968);
    *(_WORD *)(v100 + 672) = 0;
    *(_DWORD *)(v100 + 676) = 0;
    *(_QWORD *)(v100 + 680) = 0;
    sub_140378DE0(v100 + 688);
    *(_DWORD *)(v100 + 1000) = -1;
    *(_DWORD *)(v100 + 1004) = 0;
    v101 = *(_QWORD *)(p_n0x658F + 3968);
    *(_WORD *)(v101 + 1008) = 0;
    *(_DWORD *)(v101 + 1012) = 0;
    *(_QWORD *)(v101 + 1016) = 0;
    sub_140378DE0(v101 + 1024);
    *(_DWORD *)(v101 + 1336) = -1;
    *(_DWORD *)(v101 + 1340) = 0;
    v102 = *(_QWORD *)(p_n0x658F + 3968);
    *(_WORD *)(v102 + 1344) = 0;
    *(_DWORD *)(v102 + 1348) = 0;
    *(_QWORD *)(v102 + 1352) = 0;
    sub_140378DE0(v102 + 1360);
    *(_DWORD *)(v102 + 1672) = -1;
    *(_DWORD *)(v102 + 1676) = 0;
  }
  *(_WORD *)(p_n0x658F + 3976) = 0;
  *(_DWORD *)(p_n0x658F + 3980) = 0;
  *(_BYTE *)(p_n0x658F + 2432) = 0;
  v103 = *(_QWORD *)(p_n0x658F + 4344);
  if ( v103 )
  {
    sub_1401AD950(v103);
    *(_BYTE *)(*(_QWORD *)(p_n0x658F + 4344) + 448LL) = 0;
  }
  *(_BYTE *)(p_n0x658F + 1364) = 0;
  v104 = *(_QWORD *)(p_n0x658F + 4480);
  if ( v104 )
  {
    *(_WORD *)v104 = 0;
    v105 = GetTickCount();
    *(_BYTE *)(v104 + 2) = -1;
    *(_DWORD *)(v104 + 4) = v105;
    *(_DWORD *)(v104 + 8) = 0;
    *(_DWORD *)(v104 + 13) = -1;
    *(_QWORD *)(v104 + 18) = -1;
    *(_BYTE *)(v104 + 12) = 0;
    *(_BYTE *)(v104 + 17) = -1;
    *(_WORD *)(v104 + 26) = -1;
    *(_DWORD *)(v104 + 28) = GetTickCount();
    *(_DWORD *)(v104 + 32) = -1;
    *(_WORD *)(v104 + 36) = -256;
    *(_BYTE *)(v104 + 38) = -1;
    *(_DWORD *)(v104 + 40) = GetTickCount();
  }
  v106 = *(_QWORD *)(p_n0x658F + 4488);
  if ( v106 )
  {
    *(_BYTE *)v106 = 0;
    *(_OWORD *)(v106 + 1) = 0;
    *(_OWORD *)(v106 + 17) = 0;
    *(_OWORD *)(v106 + 26) = 0;
    *(_DWORD *)(v106 + 42) = 0;
    *(_BYTE *)(v106 + 46) = 0;
    *(_QWORD *)(v106 + 48) = 0;
  }
  *(_WORD *)(p_n0x658F + 1365) = -1;
  *(_DWORD *)(p_n0x658F + 2232) = 0;
  *(_BYTE *)(p_n0x658F + 3777) = 0;
  *(_DWORD *)(p_n0x658F + 3860) = 99999;
  *(_BYTE *)(p_n0x658F + 3864) = 0;
  *(_BYTE *)(p_n0x658F + 3872) = 0;
  if ( !*(_BYTE *)(p_n0x658F + 5228) )
  {
    *(_BYTE *)(p_n0x658F + 2236) = 0;
    v107 = *(_QWORD *)(p_n0x658F + 2288);
    if ( v107 )
      sub_1403B8340(v107);
  }
  *(_DWORD *)(p_n0x658F + 2240) = -1;
  *(_DWORD *)(p_n0x658F + 2244) = TickCount_1;
  *(_DWORD *)(p_n0x658F + 2248) = TickCount_1;
  *(_DWORD *)(p_n0x658F + 5444) = -1;
  *(_DWORD *)(p_n0x658F + 5448) = GetTickCount();
  *(_BYTE *)(p_n0x658F + 3886) = 0;
  if ( *(_QWORD *)(p_n0x658F + 4000) )
  {
    n100 = 0;
    do
    {
      v109 = 3LL * n100;
      v110 = *(_QWORD *)(p_n0x658F + 4000);
      *(_QWORD *)(v110 + 4 * v109) = 0;
      *(_DWORD *)(v110 + 4 * v109 + 8) = 0;
      v111 = 3 * (n100 + 1LL);
      v112 = *(_QWORD *)(p_n0x658F + 4000);
      *(_QWORD *)(v112 + 4 * v111) = 0;
      *(_DWORD *)(v112 + 4 * v111 + 8) = 0;
      v113 = 3 * (n100 + 2LL);
      v114 = *(_QWORD *)(p_n0x658F + 4000);
      *(_QWORD *)(v114 + 4 * v113) = 0;
      *(_DWORD *)(v114 + 4 * v113 + 8) = 0;
      v115 = 3 * (n100 + 3LL);
      v116 = *(_QWORD *)(p_n0x658F + 4000);
      *(_QWORD *)(v116 + 4 * v115) = 0;
      *(_DWORD *)(v116 + 4 * v115 + 8) = 0;
      v117 = 3 * (n100 + 4LL);
      v118 = *(_QWORD *)(p_n0x658F + 4000);
      *(_QWORD *)(v118 + 4 * v117) = 0;
      *(_DWORD *)(v118 + 4 * v117 + 8) = 0;
      v119 = 3 * (n100 + 5LL);
      v120 = *(_QWORD *)(p_n0x658F + 4000);
      *(_QWORD *)(v120 + 4 * v119) = 0;
      *(_DWORD *)(v120 + 4 * v119 + 8) = 0;
      v121 = 3 * (n100 + 6LL);
      v122 = *(_QWORD *)(p_n0x658F + 4000);
      *(_QWORD *)(v122 + 4 * v121) = 0;
      *(_DWORD *)(v122 + 4 * v121 + 8) = 0;
      v123 = 3 * (n100 + 7LL);
      v124 = *(_QWORD *)(p_n0x658F + 4000);
      *(_QWORD *)(v124 + 4 * v123) = 0;
      *(_DWORD *)(v124 + 4 * v123 + 8) = 0;
      v125 = 3 * (n100 + 8LL);
      v126 = *(_QWORD *)(p_n0x658F + 4000);
      *(_QWORD *)(v126 + 4 * v125) = 0;
      *(_DWORD *)(v126 + 4 * v125 + 8) = 0;
      n100_1 = n100;
      n100 += 10;
      v128 = 3 * (n100_1 + 9);
      v129 = *(_QWORD *)(p_n0x658F + 4000);
      *(_QWORD *)(v129 + 4 * v128) = 0;
      *(_DWORD *)(v129 + 4 * v128 + 8) = 0;
    }
    while ( (int)n100 < 100 );
  }
  *(_BYTE *)(p_n0x658F + 4008) = 0;
  *(_DWORD *)(p_n0x658F + 4012) = TickCount_1;
  *(_DWORD *)(p_n0x658F + 4016) = 0;
  *(_WORD *)(p_n0x658F + 4020) = 0;
  *(_QWORD *)(p_n0x658F + 4024) = 0;
  *(_WORD *)(p_n0x658F + 4035) = 0;
  *(_WORD *)(p_n0x658F + 4032) = 0;
  *(_BYTE *)(p_n0x658F + 4034) = 0;
  *(_BYTE *)(p_n0x658F + 4048) = 0;
  *(_DWORD *)(p_n0x658F + 4052) = TickCount_1;
  *(_DWORD *)(p_n0x658F + 4112) = 0;
  v130 = *(_QWORD *)(p_n0x658F + 4056);
  if ( v130 )
  {
    *(_WORD *)v130 = 0;
    *(_QWORD *)(v130 + 2) = 0;
    *(_WORD *)(v130 + 10) = 0;
    *(_BYTE *)(v130 + 12) = 0;
    v131 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v131 + 13) = 0;
    *(_QWORD *)(v131 + 15) = 0;
    *(_WORD *)(v131 + 23) = 0;
    *(_BYTE *)(v131 + 25) = 0;
    v132 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v132 + 26) = 0;
    *(_QWORD *)(v132 + 28) = 0;
    *(_WORD *)(v132 + 36) = 0;
    *(_BYTE *)(v132 + 38) = 0;
    v133 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v133 + 39) = 0;
    *(_QWORD *)(v133 + 41) = 0;
    *(_WORD *)(v133 + 49) = 0;
    *(_BYTE *)(v133 + 51) = 0;
    v134 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v134 + 52) = 0;
    *(_QWORD *)(v134 + 54) = 0;
    *(_WORD *)(v134 + 62) = 0;
    *(_BYTE *)(v134 + 64) = 0;
    v135 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v135 + 65) = 0;
    *(_QWORD *)(v135 + 67) = 0;
    *(_WORD *)(v135 + 75) = 0;
    *(_BYTE *)(v135 + 77) = 0;
    v136 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v136 + 78) = 0;
    *(_QWORD *)(v136 + 80) = 0;
    *(_WORD *)(v136 + 88) = 0;
    *(_BYTE *)(v136 + 90) = 0;
    v137 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v137 + 91) = 0;
    *(_QWORD *)(v137 + 93) = 0;
    *(_WORD *)(v137 + 101) = 0;
    *(_BYTE *)(v137 + 103) = 0;
    v138 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v138 + 104) = 0;
    *(_QWORD *)(v138 + 106) = 0;
    *(_WORD *)(v138 + 114) = 0;
    *(_BYTE *)(v138 + 116) = 0;
    v139 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v139 + 117) = 0;
    *(_QWORD *)(v139 + 119) = 0;
    *(_WORD *)(v139 + 127) = 0;
    *(_BYTE *)(v139 + 129) = 0;
    v140 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v140 + 130) = 0;
    *(_QWORD *)(v140 + 132) = 0;
    *(_WORD *)(v140 + 140) = 0;
    *(_BYTE *)(v140 + 142) = 0;
    v141 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v141 + 143) = 0;
    *(_QWORD *)(v141 + 145) = 0;
    *(_WORD *)(v141 + 153) = 0;
    *(_BYTE *)(v141 + 155) = 0;
    v142 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v142 + 156) = 0;
    *(_QWORD *)(v142 + 158) = 0;
    *(_WORD *)(v142 + 166) = 0;
    *(_BYTE *)(v142 + 168) = 0;
    v143 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v143 + 169) = 0;
    *(_QWORD *)(v143 + 171) = 0;
    *(_WORD *)(v143 + 179) = 0;
    *(_BYTE *)(v143 + 181) = 0;
    v144 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v144 + 182) = 0;
    *(_QWORD *)(v144 + 184) = 0;
    *(_WORD *)(v144 + 192) = 0;
    *(_BYTE *)(v144 + 194) = 0;
    v145 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v145 + 195) = 0;
    *(_QWORD *)(v145 + 197) = 0;
    *(_WORD *)(v145 + 205) = 0;
    *(_BYTE *)(v145 + 207) = 0;
    v146 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v146 + 208) = 0;
    *(_QWORD *)(v146 + 210) = 0;
    *(_WORD *)(v146 + 218) = 0;
    *(_BYTE *)(v146 + 220) = 0;
    v147 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v147 + 221) = 0;
    *(_QWORD *)(v147 + 223) = 0;
    *(_WORD *)(v147 + 231) = 0;
    *(_BYTE *)(v147 + 233) = 0;
    v148 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v148 + 234) = 0;
    *(_QWORD *)(v148 + 236) = 0;
    *(_WORD *)(v148 + 244) = 0;
    *(_BYTE *)(v148 + 246) = 0;
    v149 = *(_QWORD *)(p_n0x658F + 4056);
    *(_WORD *)(v149 + 247) = 0;
    *(_QWORD *)(v149 + 249) = 0;
    *(_WORD *)(v149 + 257) = 0;
    *(_BYTE *)(v149 + 259) = 0;
  }
  *(_WORD *)(p_n0x658F + 4064) = 0;
  *(_BYTE *)(p_n0x658F + 4066) = 0;
  *(__m128i *)(p_n0x658F + 4067) = si128;
  *(__m128i *)(p_n0x658F + 4083) = si128;
  *(_QWORD *)(p_n0x658F + 4098) = si128.m128i_i64[0];
  *(_WORD *)(p_n0x658F + 4106) = 0;
  *(_DWORD *)(p_n0x658F + 4108) = 0;
  *(_QWORD *)(p_n0x658F + 4116) = -1;
  *(_DWORD *)(p_n0x658F + 4124) = -1;
  *(_DWORD *)(p_n0x658F + 4128) = 0;
  *(_BYTE *)(p_n0x658F + 4132) = 0;
  v150 = *(_DWORD **)(p_n0x658F + 4136);
  if ( v150 )
  {
    *v150 = -1;
    *(_DWORD *)(*(_QWORD *)(p_n0x658F + 4136) + 12LL) = -1;
    *(_DWORD *)(*(_QWORD *)(p_n0x658F + 4136) + 24LL) = -1;
    *(_DWORD *)(*(_QWORD *)(p_n0x658F + 4136) + 36LL) = -1;
    *(_DWORD *)(*(_QWORD *)(p_n0x658F + 4136) + 48LL) = -1;
  }
  *(_QWORD *)(p_n0x658F + 4144) = 0;
  *(_BYTE *)(p_n0x658F + 4183) = 0;
  *(_WORD *)(p_n0x658F + 4133) = 0;
  *(_WORD *)(p_n0x658F + 4178) = 0;
  *(_QWORD *)(p_n0x658F + 4152) = -1;
  *(_QWORD *)(p_n0x658F + 4160) = 0;
  *(_WORD *)(p_n0x658F + 4168) = 0;
  *(_BYTE *)(p_n0x658F + 4170) = 0;
  *(_BYTE *)(p_n0x658F + 4181) = 0;
  *(_DWORD *)(p_n0x658F + 4184) = 0;
  *(_DWORD *)(p_n0x658F + 4172) = -1;
  *(_BYTE *)(p_n0x658F + 4176) = 0;
  *(_BYTE *)(p_n0x658F + 4192) = 0;
  *(_DWORD *)(p_n0x658F + 4196) = 0;
  *(_QWORD *)(p_n0x658F + 4200) = -1;
  *(_QWORD *)(p_n0x658F + 4208) = -1;
  *(_DWORD *)(p_n0x658F + 4216) = 0;
  *(_DWORD *)(p_n0x658F + 4220) = -1;
  *(_WORD *)(p_n0x658F + 4224) = 0;
  *(_BYTE *)(p_n0x658F + 4226) = 0;
  *(_QWORD *)(p_n0x658F + 4228) = 0;
  *(_DWORD *)(p_n0x658F + 4236) = 99;
  *(_DWORD *)(p_n0x658F + 4240) = -1;
  *(_QWORD *)(p_n0x658F + 4244) = 0;
  *(_BYTE *)(p_n0x658F + 4252) = 99;
  *(__m128i *)(p_n0x658F + 4253) = si128;
  *(__m128i *)(p_n0x658F + 4269) = si128;
  *(_DWORD *)(p_n0x658F + 4285) = _mm_cvtsi128_si32(si128);
  *(_BYTE *)(p_n0x658F + 4289) = 0;
  *(__m128i *)(p_n0x658F + 5108) = si128;
  *(__m128i *)(p_n0x658F + 5124) = si128;
  *(__m128i *)(p_n0x658F + 5140) = si128;
  *(__m128i *)(p_n0x658F + 5156) = si128;
  *(__m128i *)(p_n0x658F + 5168) = si128;
  *(_BYTE *)(p_n0x658F + 5184) = 0;
  v151 = *(_QWORD *)(p_n0x658F + 4296);
  if ( v151 )
  {
    *(_DWORD *)v151 = -1;
    *(_DWORD *)(v151 + 4) = 0;
    *(_WORD *)(v151 + 8) = 0;
    *(_QWORD *)(v151 + 12) = 0;
    *(_QWORD *)(v151 + 24) = 0;
    *(_QWORD *)(v151 + 32) = 0;
    *(_QWORD *)(v151 + 40) = 0;
    *(_QWORD *)(v151 + 48) = 0;
    *(_QWORD *)(v151 + 56) = 0;
    *(_QWORD *)(v151 + 64) = 0;
    *(_QWORD *)(v151 + 72) = 0;
    *(_QWORD *)(v151 + 80) = 0;
    *(_BYTE *)(v151 + 88) = 0;
  }
  if ( *(_QWORD *)(p_n0x658F + 4296) )
  {
    n60 = 0;
    do
    {
      v153 = *(_QWORD *)(p_n0x658F + 4296);
      v154 = 96LL * n60;
      *(_DWORD *)(v154 + v153) = -1;
      *(_DWORD *)(v154 + v153 + 4) = 0;
      *(_WORD *)(v154 + v153 + 8) = 0;
      *(_QWORD *)(v154 + v153 + 12) = 0;
      *(_QWORD *)(v154 + v153 + 24) = 0;
      *(_QWORD *)(v154 + v153 + 32) = 0;
      *(_QWORD *)(v154 + v153 + 40) = 0;
      *(_QWORD *)(v154 + v153 + 48) = 0;
      *(_QWORD *)(v154 + v153 + 56) = 0;
      *(_QWORD *)(v154 + v153 + 64) = 0;
      *(_QWORD *)(v154 + v153 + 72) = 0;
      *(_QWORD *)(v154 + v153 + 80) = 0;
      *(_BYTE *)(v154 + v153 + 88) = 0;
      v155 = *(_QWORD *)(p_n0x658F + 4296);
      v156 = 96 * (n60 + 1LL);
      *(_DWORD *)(v156 + v155) = -1;
      *(_DWORD *)(v156 + v155 + 4) = 0;
      *(_WORD *)(v156 + v155 + 8) = 0;
      *(_QWORD *)(v156 + v155 + 12) = 0;
      *(_QWORD *)(v156 + v155 + 24) = 0;
      *(_QWORD *)(v156 + v155 + 32) = 0;
      *(_QWORD *)(v156 + v155 + 40) = 0;
      *(_QWORD *)(v156 + v155 + 48) = 0;
      *(_QWORD *)(v156 + v155 + 56) = 0;
      *(_QWORD *)(v156 + v155 + 64) = 0;
      *(_QWORD *)(v156 + v155 + 72) = 0;
      *(_QWORD *)(v156 + v155 + 80) = 0;
      *(_BYTE *)(v156 + v155 + 88) = 0;
      v157 = *(_QWORD *)(p_n0x658F + 4296);
      v158 = 96 * (n60 + 2LL);
      *(_DWORD *)(v158 + v157) = -1;
      *(_DWORD *)(v158 + v157 + 4) = 0;
      *(_WORD *)(v158 + v157 + 8) = 0;
      *(_QWORD *)(v158 + v157 + 12) = 0;
      *(_QWORD *)(v158 + v157 + 24) = 0;
      *(_QWORD *)(v158 + v157 + 32) = 0;
      *(_QWORD *)(v158 + v157 + 40) = 0;
      *(_QWORD *)(v158 + v157 + 48) = 0;
      *(_QWORD *)(v158 + v157 + 56) = 0;
      *(_QWORD *)(v158 + v157 + 64) = 0;
      *(_QWORD *)(v158 + v157 + 72) = 0;
      *(_QWORD *)(v158 + v157 + 80) = 0;
      *(_BYTE *)(v158 + v157 + 88) = 0;
      v159 = *(_QWORD *)(p_n0x658F + 4296);
      v160 = 96 * (n60 + 3LL);
      *(_DWORD *)(v160 + v159) = -1;
      *(_DWORD *)(v160 + v159 + 4) = 0;
      *(_WORD *)(v160 + v159 + 8) = 0;
      *(_QWORD *)(v160 + v159 + 12) = 0;
      *(_QWORD *)(v160 + v159 + 24) = 0;
      *(_QWORD *)(v160 + v159 + 32) = 0;
      *(_QWORD *)(v160 + v159 + 40) = 0;
      *(_QWORD *)(v160 + v159 + 48) = 0;
      *(_QWORD *)(v160 + v159 + 56) = 0;
      *(_QWORD *)(v160 + v159 + 64) = 0;
      *(_QWORD *)(v160 + v159 + 72) = 0;
      *(_QWORD *)(v160 + v159 + 80) = 0;
      *(_BYTE *)(v160 + v159 + 88) = 0;
      v161 = *(_QWORD *)(p_n0x658F + 4296);
      v162 = 96 * (n60 + 4LL);
      *(_DWORD *)(v162 + v161) = -1;
      *(_DWORD *)(v162 + v161 + 4) = 0;
      *(_WORD *)(v162 + v161 + 8) = 0;
      *(_QWORD *)(v162 + v161 + 12) = 0;
      *(_QWORD *)(v162 + v161 + 24) = 0;
      *(_QWORD *)(v162 + v161 + 32) = 0;
      *(_QWORD *)(v162 + v161 + 40) = 0;
      *(_QWORD *)(v162 + v161 + 48) = 0;
      *(_QWORD *)(v162 + v161 + 56) = 0;
      *(_QWORD *)(v162 + v161 + 64) = 0;
      *(_QWORD *)(v162 + v161 + 72) = 0;
      *(_QWORD *)(v162 + v161 + 80) = 0;
      *(_BYTE *)(v162 + v161 + 88) = 0;
      v163 = *(_QWORD *)(p_n0x658F + 4296);
      v164 = 96 * (n60 + 5LL);
      *(_DWORD *)(v164 + v163) = -1;
      *(_DWORD *)(v164 + v163 + 4) = 0;
      *(_WORD *)(v164 + v163 + 8) = 0;
      *(_QWORD *)(v164 + v163 + 12) = 0;
      *(_QWORD *)(v164 + v163 + 24) = 0;
      *(_QWORD *)(v164 + v163 + 32) = 0;
      *(_QWORD *)(v164 + v163 + 40) = 0;
      *(_QWORD *)(v164 + v163 + 48) = 0;
      *(_QWORD *)(v164 + v163 + 56) = 0;
      *(_QWORD *)(v164 + v163 + 64) = 0;
      *(_QWORD *)(v164 + v163 + 72) = 0;
      *(_QWORD *)(v164 + v163 + 80) = 0;
      *(_BYTE *)(v164 + v163 + 88) = 0;
      v165 = *(_QWORD *)(p_n0x658F + 4296);
      v166 = 96 * (n60 + 6LL);
      *(_DWORD *)(v166 + v165) = -1;
      *(_DWORD *)(v166 + v165 + 4) = 0;
      *(_WORD *)(v166 + v165 + 8) = 0;
      *(_QWORD *)(v166 + v165 + 12) = 0;
      *(_QWORD *)(v166 + v165 + 24) = 0;
      *(_QWORD *)(v166 + v165 + 32) = 0;
      *(_QWORD *)(v166 + v165 + 40) = 0;
      *(_QWORD *)(v166 + v165 + 48) = 0;
      *(_QWORD *)(v166 + v165 + 56) = 0;
      *(_QWORD *)(v166 + v165 + 64) = 0;
      *(_QWORD *)(v166 + v165 + 72) = 0;
      *(_QWORD *)(v166 + v165 + 80) = 0;
      *(_BYTE *)(v166 + v165 + 88) = 0;
      v167 = *(_QWORD *)(p_n0x658F + 4296);
      v168 = 96 * (n60 + 7LL);
      *(_DWORD *)(v168 + v167) = -1;
      *(_DWORD *)(v168 + v167 + 4) = 0;
      *(_WORD *)(v168 + v167 + 8) = 0;
      *(_QWORD *)(v168 + v167 + 12) = 0;
      *(_QWORD *)(v168 + v167 + 24) = 0;
      *(_QWORD *)(v168 + v167 + 32) = 0;
      *(_QWORD *)(v168 + v167 + 40) = 0;
      *(_QWORD *)(v168 + v167 + 48) = 0;
      *(_QWORD *)(v168 + v167 + 56) = 0;
      *(_QWORD *)(v168 + v167 + 64) = 0;
      *(_QWORD *)(v168 + v167 + 72) = 0;
      *(_QWORD *)(v168 + v167 + 80) = 0;
      *(_BYTE *)(v168 + v167 + 88) = 0;
      v169 = *(_QWORD *)(p_n0x658F + 4296);
      v170 = 96 * (n60 + 8LL);
      *(_DWORD *)(v170 + v169) = -1;
      *(_DWORD *)(v170 + v169 + 4) = 0;
      *(_WORD *)(v170 + v169 + 8) = 0;
      *(_QWORD *)(v170 + v169 + 12) = 0;
      *(_QWORD *)(v170 + v169 + 24) = 0;
      *(_QWORD *)(v170 + v169 + 32) = 0;
      *(_QWORD *)(v170 + v169 + 40) = 0;
      *(_QWORD *)(v170 + v169 + 48) = 0;
      *(_QWORD *)(v170 + v169 + 56) = 0;
      *(_QWORD *)(v170 + v169 + 64) = 0;
      *(_QWORD *)(v170 + v169 + 72) = 0;
      *(_QWORD *)(v170 + v169 + 80) = 0;
      *(_BYTE *)(v170 + v169 + 88) = 0;
      v171 = *(_QWORD *)(p_n0x658F + 4296);
      v172 = 96 * (n60 + 9LL);
      *(_DWORD *)(v172 + v171) = -1;
      *(_DWORD *)(v172 + v171 + 4) = 0;
      *(_WORD *)(v172 + v171 + 8) = 0;
      *(_QWORD *)(v172 + v171 + 12) = 0;
      *(_QWORD *)(v172 + v171 + 24) = 0;
      *(_QWORD *)(v172 + v171 + 32) = 0;
      *(_QWORD *)(v172 + v171 + 40) = 0;
      *(_QWORD *)(v172 + v171 + 48) = 0;
      *(_QWORD *)(v172 + v171 + 56) = 0;
      *(_QWORD *)(v172 + v171 + 64) = 0;
      *(_QWORD *)(v172 + v171 + 72) = 0;
      *(_QWORD *)(v172 + v171 + 80) = 0;
      *(_BYTE *)(v172 + v171 + 88) = 0;
      v173 = *(_QWORD *)(p_n0x658F + 4296);
      v174 = 96 * (n60 + 10LL);
      *(_DWORD *)(v174 + v173) = -1;
      *(_DWORD *)(v174 + v173 + 4) = 0;
      *(_WORD *)(v174 + v173 + 8) = 0;
      *(_QWORD *)(v174 + v173 + 12) = 0;
      *(_QWORD *)(v174 + v173 + 24) = 0;
      *(_QWORD *)(v174 + v173 + 32) = 0;
      *(_QWORD *)(v174 + v173 + 40) = 0;
      *(_QWORD *)(v174 + v173 + 48) = 0;
      *(_QWORD *)(v174 + v173 + 56) = 0;
      *(_QWORD *)(v174 + v173 + 64) = 0;
      *(_QWORD *)(v174 + v173 + 72) = 0;
      *(_QWORD *)(v174 + v173 + 80) = 0;
      *(_BYTE *)(v174 + v173 + 88) = 0;
      v175 = *(_QWORD *)(p_n0x658F + 4296);
      v176 = 96 * (n60 + 11LL);
      *(_DWORD *)(v176 + v175) = -1;
      *(_DWORD *)(v176 + v175 + 4) = 0;
      *(_WORD *)(v176 + v175 + 8) = 0;
      *(_QWORD *)(v176 + v175 + 12) = 0;
      *(_QWORD *)(v176 + v175 + 24) = 0;
      *(_QWORD *)(v176 + v175 + 32) = 0;
      *(_QWORD *)(v176 + v175 + 40) = 0;
      *(_QWORD *)(v176 + v175 + 48) = 0;
      *(_QWORD *)(v176 + v175 + 56) = 0;
      *(_QWORD *)(v176 + v175 + 64) = 0;
      *(_QWORD *)(v176 + v175 + 72) = 0;
      *(_QWORD *)(v176 + v175 + 80) = 0;
      *(_BYTE *)(v176 + v175 + 88) = 0;
      v177 = *(_QWORD *)(p_n0x658F + 4296);
      v178 = 96 * (n60 + 12LL);
      *(_DWORD *)(v178 + v177) = -1;
      *(_DWORD *)(v178 + v177 + 4) = 0;
      *(_WORD *)(v178 + v177 + 8) = 0;
      *(_QWORD *)(v178 + v177 + 12) = 0;
      *(_QWORD *)(v178 + v177 + 24) = 0;
      *(_QWORD *)(v178 + v177 + 32) = 0;
      *(_QWORD *)(v178 + v177 + 40) = 0;
      *(_QWORD *)(v178 + v177 + 48) = 0;
      *(_QWORD *)(v178 + v177 + 56) = 0;
      *(_QWORD *)(v178 + v177 + 64) = 0;
      *(_QWORD *)(v178 + v177 + 72) = 0;
      *(_QWORD *)(v178 + v177 + 80) = 0;
      *(_BYTE *)(v178 + v177 + 88) = 0;
      v179 = *(_QWORD *)(p_n0x658F + 4296);
      v180 = 96 * (n60 + 13LL);
      *(_DWORD *)(v180 + v179) = -1;
      *(_DWORD *)(v180 + v179 + 4) = 0;
      *(_WORD *)(v180 + v179 + 8) = 0;
      *(_QWORD *)(v180 + v179 + 12) = 0;
      *(_QWORD *)(v180 + v179 + 24) = 0;
      *(_QWORD *)(v180 + v179 + 32) = 0;
      *(_QWORD *)(v180 + v179 + 40) = 0;
      *(_QWORD *)(v180 + v179 + 48) = 0;
      *(_QWORD *)(v180 + v179 + 56) = 0;
      *(_QWORD *)(v180 + v179 + 64) = 0;
      *(_QWORD *)(v180 + v179 + 72) = 0;
      *(_QWORD *)(v180 + v179 + 80) = 0;
      *(_BYTE *)(v180 + v179 + 88) = 0;
      n60_2 = n60;
      n60 += 15;
      v182 = 3 * (n60_2 + 14);
      v183 = *(_QWORD *)(p_n0x658F + 4296);
      v182 *= 32;
      *(_DWORD *)(v182 + v183) = -1;
      *(_DWORD *)(v182 + v183 + 4) = 0;
      *(_WORD *)(v182 + v183 + 8) = 0;
      *(_QWORD *)(v182 + v183 + 12) = 0;
      *(_QWORD *)(v182 + v183 + 24) = 0;
      *(_QWORD *)(v182 + v183 + 32) = 0;
      *(_QWORD *)(v182 + v183 + 40) = 0;
      *(_QWORD *)(v182 + v183 + 48) = 0;
      *(_QWORD *)(v182 + v183 + 56) = 0;
      *(_QWORD *)(v182 + v183 + 64) = 0;
      *(_QWORD *)(v182 + v183 + 72) = 0;
      *(_QWORD *)(v182 + v183 + 80) = 0;
      *(_BYTE *)(v182 + v183 + 88) = 0;
    }
    while ( (int)n60 < 60 );
  }
  if ( *(_QWORD *)(p_n0x658F + 4304) )
  {
    n60_1 = 0;
    do
    {
      v185 = *(_QWORD *)(p_n0x658F + 4304);
      v186 = 96LL * n60_1;
      *(_DWORD *)(v186 + v185) = -1;
      *(_DWORD *)(v186 + v185 + 4) = 0;
      *(_WORD *)(v186 + v185 + 8) = 0;
      *(_QWORD *)(v186 + v185 + 12) = 0;
      *(_QWORD *)(v186 + v185 + 24) = 0;
      *(_QWORD *)(v186 + v185 + 32) = 0;
      *(_QWORD *)(v186 + v185 + 40) = 0;
      *(_QWORD *)(v186 + v185 + 48) = 0;
      *(_QWORD *)(v186 + v185 + 56) = 0;
      *(_QWORD *)(v186 + v185 + 64) = 0;
      *(_QWORD *)(v186 + v185 + 72) = 0;
      *(_QWORD *)(v186 + v185 + 80) = 0;
      *(_BYTE *)(v186 + v185 + 88) = 0;
      v187 = *(_QWORD *)(p_n0x658F + 4304);
      v188 = 96 * (n60_1 + 1LL);
      *(_DWORD *)(v188 + v187) = -1;
      *(_DWORD *)(v188 + v187 + 4) = 0;
      *(_WORD *)(v188 + v187 + 8) = 0;
      *(_QWORD *)(v188 + v187 + 12) = 0;
      *(_QWORD *)(v188 + v187 + 24) = 0;
      *(_QWORD *)(v188 + v187 + 32) = 0;
      *(_QWORD *)(v188 + v187 + 40) = 0;
      *(_QWORD *)(v188 + v187 + 48) = 0;
      *(_QWORD *)(v188 + v187 + 56) = 0;
      *(_QWORD *)(v188 + v187 + 64) = 0;
      *(_QWORD *)(v188 + v187 + 72) = 0;
      *(_QWORD *)(v188 + v187 + 80) = 0;
      *(_BYTE *)(v188 + v187 + 88) = 0;
      v189 = *(_QWORD *)(p_n0x658F + 4304);
      v190 = 96 * (n60_1 + 2LL);
      *(_DWORD *)(v190 + v189) = -1;
      *(_DWORD *)(v190 + v189 + 4) = 0;
      *(_WORD *)(v190 + v189 + 8) = 0;
      *(_QWORD *)(v190 + v189 + 12) = 0;
      *(_QWORD *)(v190 + v189 + 24) = 0;
      *(_QWORD *)(v190 + v189 + 32) = 0;
      *(_QWORD *)(v190 + v189 + 40) = 0;
      *(_QWORD *)(v190 + v189 + 48) = 0;
      *(_QWORD *)(v190 + v189 + 56) = 0;
      *(_QWORD *)(v190 + v189 + 64) = 0;
      *(_QWORD *)(v190 + v189 + 72) = 0;
      *(_QWORD *)(v190 + v189 + 80) = 0;
      *(_BYTE *)(v190 + v189 + 88) = 0;
      v191 = *(_QWORD *)(p_n0x658F + 4304);
      v192 = 96 * (n60_1 + 3LL);
      *(_DWORD *)(v192 + v191) = -1;
      *(_DWORD *)(v192 + v191 + 4) = 0;
      *(_WORD *)(v192 + v191 + 8) = 0;
      *(_QWORD *)(v192 + v191 + 12) = 0;
      *(_QWORD *)(v192 + v191 + 24) = 0;
      *(_QWORD *)(v192 + v191 + 32) = 0;
      *(_QWORD *)(v192 + v191 + 40) = 0;
      *(_QWORD *)(v192 + v191 + 48) = 0;
      *(_QWORD *)(v192 + v191 + 56) = 0;
      *(_QWORD *)(v192 + v191 + 64) = 0;
      *(_QWORD *)(v192 + v191 + 72) = 0;
      *(_QWORD *)(v192 + v191 + 80) = 0;
      *(_BYTE *)(v192 + v191 + 88) = 0;
      v193 = *(_QWORD *)(p_n0x658F + 4304);
      v194 = 96 * (n60_1 + 4LL);
      *(_DWORD *)(v194 + v193) = -1;
      *(_DWORD *)(v194 + v193 + 4) = 0;
      *(_WORD *)(v194 + v193 + 8) = 0;
      *(_QWORD *)(v194 + v193 + 12) = 0;
      *(_QWORD *)(v194 + v193 + 24) = 0;
      *(_QWORD *)(v194 + v193 + 32) = 0;
      *(_QWORD *)(v194 + v193 + 40) = 0;
      *(_QWORD *)(v194 + v193 + 48) = 0;
      *(_QWORD *)(v194 + v193 + 56) = 0;
      *(_QWORD *)(v194 + v193 + 64) = 0;
      *(_QWORD *)(v194 + v193 + 72) = 0;
      *(_QWORD *)(v194 + v193 + 80) = 0;
      *(_BYTE *)(v194 + v193 + 88) = 0;
      v195 = *(_QWORD *)(p_n0x658F + 4304);
      v196 = 96 * (n60_1 + 5LL);
      *(_DWORD *)(v196 + v195) = -1;
      *(_DWORD *)(v196 + v195 + 4) = 0;
      *(_WORD *)(v196 + v195 + 8) = 0;
      *(_QWORD *)(v196 + v195 + 12) = 0;
      *(_QWORD *)(v196 + v195 + 24) = 0;
      *(_QWORD *)(v196 + v195 + 32) = 0;
      *(_QWORD *)(v196 + v195 + 40) = 0;
      *(_QWORD *)(v196 + v195 + 48) = 0;
      *(_QWORD *)(v196 + v195 + 56) = 0;
      *(_QWORD *)(v196 + v195 + 64) = 0;
      *(_QWORD *)(v196 + v195 + 72) = 0;
      *(_QWORD *)(v196 + v195 + 80) = 0;
      *(_BYTE *)(v196 + v195 + 88) = 0;
      v197 = *(_QWORD *)(p_n0x658F + 4304);
      v198 = 96 * (n60_1 + 6LL);
      *(_DWORD *)(v198 + v197) = -1;
      *(_DWORD *)(v198 + v197 + 4) = 0;
      *(_WORD *)(v198 + v197 + 8) = 0;
      *(_QWORD *)(v198 + v197 + 12) = 0;
      *(_QWORD *)(v198 + v197 + 24) = 0;
      *(_QWORD *)(v198 + v197 + 32) = 0;
      *(_QWORD *)(v198 + v197 + 40) = 0;
      *(_QWORD *)(v198 + v197 + 48) = 0;
      *(_QWORD *)(v198 + v197 + 56) = 0;
      *(_QWORD *)(v198 + v197 + 64) = 0;
      *(_QWORD *)(v198 + v197 + 72) = 0;
      *(_QWORD *)(v198 + v197 + 80) = 0;
      *(_BYTE *)(v198 + v197 + 88) = 0;
      v199 = *(_QWORD *)(p_n0x658F + 4304);
      v200 = 96 * (n60_1 + 7LL);
      *(_DWORD *)(v200 + v199) = -1;
      *(_DWORD *)(v200 + v199 + 4) = 0;
      *(_WORD *)(v200 + v199 + 8) = 0;
      *(_QWORD *)(v200 + v199 + 12) = 0;
      *(_QWORD *)(v200 + v199 + 24) = 0;
      *(_QWORD *)(v200 + v199 + 32) = 0;
      *(_QWORD *)(v200 + v199 + 40) = 0;
      *(_QWORD *)(v200 + v199 + 48) = 0;
      *(_QWORD *)(v200 + v199 + 56) = 0;
      *(_QWORD *)(v200 + v199 + 64) = 0;
      *(_QWORD *)(v200 + v199 + 72) = 0;
      *(_QWORD *)(v200 + v199 + 80) = 0;
      *(_BYTE *)(v200 + v199 + 88) = 0;
      v201 = *(_QWORD *)(p_n0x658F + 4304);
      v202 = 96 * (n60_1 + 8LL);
      *(_DWORD *)(v202 + v201) = -1;
      *(_DWORD *)(v202 + v201 + 4) = 0;
      *(_WORD *)(v202 + v201 + 8) = 0;
      *(_QWORD *)(v202 + v201 + 12) = 0;
      *(_QWORD *)(v202 + v201 + 24) = 0;
      *(_QWORD *)(v202 + v201 + 32) = 0;
      *(_QWORD *)(v202 + v201 + 40) = 0;
      *(_QWORD *)(v202 + v201 + 48) = 0;
      *(_QWORD *)(v202 + v201 + 56) = 0;
      *(_QWORD *)(v202 + v201 + 64) = 0;
      *(_QWORD *)(v202 + v201 + 72) = 0;
      *(_QWORD *)(v202 + v201 + 80) = 0;
      *(_BYTE *)(v202 + v201 + 88) = 0;
      v203 = *(_QWORD *)(p_n0x658F + 4304);
      v204 = 96 * (n60_1 + 9LL);
      *(_DWORD *)(v204 + v203) = -1;
      *(_DWORD *)(v204 + v203 + 4) = 0;
      *(_WORD *)(v204 + v203 + 8) = 0;
      *(_QWORD *)(v204 + v203 + 12) = 0;
      *(_QWORD *)(v204 + v203 + 24) = 0;
      *(_QWORD *)(v204 + v203 + 32) = 0;
      *(_QWORD *)(v204 + v203 + 40) = 0;
      *(_QWORD *)(v204 + v203 + 48) = 0;
      *(_QWORD *)(v204 + v203 + 56) = 0;
      *(_QWORD *)(v204 + v203 + 64) = 0;
      *(_QWORD *)(v204 + v203 + 72) = 0;
      *(_QWORD *)(v204 + v203 + 80) = 0;
      *(_BYTE *)(v204 + v203 + 88) = 0;
      v205 = *(_QWORD *)(p_n0x658F + 4304);
      v206 = 96 * (n60_1 + 10LL);
      *(_DWORD *)(v206 + v205) = -1;
      *(_DWORD *)(v206 + v205 + 4) = 0;
      *(_WORD *)(v206 + v205 + 8) = 0;
      *(_QWORD *)(v206 + v205 + 12) = 0;
      *(_QWORD *)(v206 + v205 + 24) = 0;
      *(_QWORD *)(v206 + v205 + 32) = 0;
      *(_QWORD *)(v206 + v205 + 40) = 0;
      *(_QWORD *)(v206 + v205 + 48) = 0;
      *(_QWORD *)(v206 + v205 + 56) = 0;
      *(_QWORD *)(v206 + v205 + 64) = 0;
      *(_QWORD *)(v206 + v205 + 72) = 0;
      *(_QWORD *)(v206 + v205 + 80) = 0;
      *(_BYTE *)(v206 + v205 + 88) = 0;
      v207 = *(_QWORD *)(p_n0x658F + 4304);
      v208 = 96 * (n60_1 + 11LL);
      *(_DWORD *)(v208 + v207) = -1;
      *(_DWORD *)(v208 + v207 + 4) = 0;
      *(_WORD *)(v208 + v207 + 8) = 0;
      *(_QWORD *)(v208 + v207 + 12) = 0;
      *(_QWORD *)(v208 + v207 + 24) = 0;
      *(_QWORD *)(v208 + v207 + 32) = 0;
      *(_QWORD *)(v208 + v207 + 40) = 0;
      *(_QWORD *)(v208 + v207 + 48) = 0;
      *(_QWORD *)(v208 + v207 + 56) = 0;
      *(_QWORD *)(v208 + v207 + 64) = 0;
      *(_QWORD *)(v208 + v207 + 72) = 0;
      *(_QWORD *)(v208 + v207 + 80) = 0;
      *(_BYTE *)(v208 + v207 + 88) = 0;
      v209 = *(_QWORD *)(p_n0x658F + 4304);
      v210 = 96 * (n60_1 + 12LL);
      *(_DWORD *)(v210 + v209) = -1;
      *(_DWORD *)(v210 + v209 + 4) = 0;
      *(_WORD *)(v210 + v209 + 8) = 0;
      *(_QWORD *)(v210 + v209 + 12) = 0;
      *(_QWORD *)(v210 + v209 + 24) = 0;
      *(_QWORD *)(v210 + v209 + 32) = 0;
      *(_QWORD *)(v210 + v209 + 40) = 0;
      *(_QWORD *)(v210 + v209 + 48) = 0;
      *(_QWORD *)(v210 + v209 + 56) = 0;
      *(_QWORD *)(v210 + v209 + 64) = 0;
      *(_QWORD *)(v210 + v209 + 72) = 0;
      *(_QWORD *)(v210 + v209 + 80) = 0;
      *(_BYTE *)(v210 + v209 + 88) = 0;
      v211 = *(_QWORD *)(p_n0x658F + 4304);
      v212 = 96 * (n60_1 + 13LL);
      *(_DWORD *)(v212 + v211) = -1;
      *(_DWORD *)(v212 + v211 + 4) = 0;
      *(_WORD *)(v212 + v211 + 8) = 0;
      *(_QWORD *)(v212 + v211 + 12) = 0;
      *(_QWORD *)(v212 + v211 + 24) = 0;
      *(_QWORD *)(v212 + v211 + 32) = 0;
      *(_QWORD *)(v212 + v211 + 40) = 0;
      *(_QWORD *)(v212 + v211 + 48) = 0;
      *(_QWORD *)(v212 + v211 + 56) = 0;
      *(_QWORD *)(v212 + v211 + 64) = 0;
      *(_QWORD *)(v212 + v211 + 72) = 0;
      *(_QWORD *)(v212 + v211 + 80) = 0;
      *(_BYTE *)(v212 + v211 + 88) = 0;
      n60_3 = n60_1;
      n60_1 += 15;
      v214 = 3 * (n60_3 + 14);
      v215 = *(_QWORD *)(p_n0x658F + 4304);
      v214 *= 32;
      *(_DWORD *)(v214 + v215) = -1;
      *(_DWORD *)(v214 + v215 + 4) = 0;
      *(_WORD *)(v214 + v215 + 8) = 0;
      *(_QWORD *)(v214 + v215 + 12) = 0;
      *(_QWORD *)(v214 + v215 + 24) = 0;
      *(_QWORD *)(v214 + v215 + 32) = 0;
      *(_QWORD *)(v214 + v215 + 40) = 0;
      *(_QWORD *)(v214 + v215 + 48) = 0;
      *(_QWORD *)(v214 + v215 + 56) = 0;
      *(_QWORD *)(v214 + v215 + 64) = 0;
      *(_QWORD *)(v214 + v215 + 72) = 0;
      *(_QWORD *)(v214 + v215 + 80) = 0;
      *(_BYTE *)(v214 + v215 + 88) = 0;
    }
    while ( (int)n60_1 < 60 );
  }
  *(_DWORD *)(p_n0x658F + 4320) = 255;
  *(_WORD *)(p_n0x658F + 4324) = 0;
  *(_BYTE *)(p_n0x658F + 4326) = 0;
  *(_QWORD *)(p_n0x658F + 4328) = 0;
  *(_DWORD *)(p_n0x658F + 4336) = 0;
  *(_DWORD *)(p_n0x658F + 4340) = TickCount_1;
  v216 = *(_QWORD *)(p_n0x658F + 4312);
  if ( v216 )
  {
    *(_DWORD *)v216 = -1;
    *(_DWORD *)(v216 + 4) = 0;
    *(_WORD *)(v216 + 8) = 0;
    *(_QWORD *)(v216 + 12) = 0;
    *(_QWORD *)(v216 + 24) = 0;
    *(_QWORD *)(v216 + 32) = 0;
    *(_QWORD *)(v216 + 40) = 0;
    *(_QWORD *)(v216 + 48) = 0;
    *(_QWORD *)(v216 + 56) = 0;
    *(_QWORD *)(v216 + 64) = 0;
    *(_QWORD *)(v216 + 72) = 0;
    *(_QWORD *)(v216 + 80) = 0;
    *(_BYTE *)(v216 + 88) = 0;
  }
  v217 = *(_QWORD *)(p_n0x658F + 4456);
  if ( v217 )
    sub_1402A35E0(v217);
  v218 = *(_DWORD **)(p_n0x658F + 4352);
  if ( v218 )
  {
    *v218 = -1;
    *(_DWORD *)(*(_QWORD *)(p_n0x658F + 4352) + 4LL) = -1;
    *(_DWORD *)(*(_QWORD *)(p_n0x658F + 4352) + 8LL) = -1;
    *(_DWORD *)(*(_QWORD *)(p_n0x658F + 4352) + 12LL) = -1;
    *(_DWORD *)(*(_QWORD *)(p_n0x658F + 4352) + 16LL) = -1;
  }
  *(_QWORD *)(p_n0x658F + 4368) = 0;
  *(_DWORD *)(p_n0x658F + 4396) = TickCount_1;
  *(_BYTE *)(p_n0x658F + 4392) = 0;
  *(_WORD *)(p_n0x658F + 4394) = 0;
  *(_QWORD *)(p_n0x658F + 736) = -1;
  *(_QWORD *)(p_n0x658F + 744) = -1;
  *(_QWORD *)(p_n0x658F + 752) = -1;
  *(_QWORD *)(p_n0x658F + 760) = -1;
  *(_QWORD *)(p_n0x658F + 768) = -1;
  *(_DWORD *)(p_n0x658F + 776) = -1;
  *(_QWORD *)(p_n0x658F + 4400) = 0;
  *(_DWORD *)(p_n0x658F + 4408) = 0;
  *(_WORD *)(p_n0x658F + 4412) = 0;
  *(_DWORD *)(p_n0x658F + 4416) = 0;
  *(_DWORD *)(p_n0x658F + 4464) = 0;
  *(_DWORD *)(p_n0x658F + 4496) = TickCount_1;
  *(_QWORD *)(p_n0x658F + 4500) = -1;
  *(_QWORD *)(p_n0x658F + 4508) = -1;
  *(_QWORD *)(p_n0x658F + 4516) = -1;
  *(_QWORD *)(p_n0x658F + 4524) = -1;
  *(_QWORD *)(p_n0x658F + 4532) = -1;
  *(_QWORD *)(p_n0x658F + 4540) = -1;
  *(_QWORD *)(p_n0x658F + 4548) = -1;
  *(_QWORD *)(p_n0x658F + 4556) = -1;
  *(_QWORD *)(p_n0x658F + 4564) = -1;
  *(_QWORD *)(p_n0x658F + 4572) = -1;
  *(_QWORD *)(p_n0x658F + 4580) = -1;
  *(_QWORD *)(p_n0x658F + 4588) = -1;
  *(_QWORD *)(p_n0x658F + 4596) = -1;
  *(_QWORD *)(p_n0x658F + 4604) = -1;
  *(_QWORD *)(p_n0x658F + 4612) = -1;
  *(_QWORD *)(p_n0x658F + 4620) = -1;
  *(_DWORD *)(p_n0x658F + 4628) = -1;
  *(_WORD *)(p_n0x658F + 4632) = 0;
  *(_DWORD *)(p_n0x658F + 4636) = TickCount_1;
  *(_DWORD *)(p_n0x658F + 4644) = TickCount_1;
  *(_DWORD *)(p_n0x658F + 4640) = TickCount_1;
  *(_DWORD *)(p_n0x658F + 4648) = TickCount_1;
  *(_WORD *)(p_n0x658F + 4652) = -256;
  *(_BYTE *)(p_n0x658F + 4654) = -1;
  *(_DWORD *)(p_n0x658F + 4662) = -1;
  *(_DWORD *)(p_n0x658F + 4668) = TickCount_1;
  *(_DWORD *)(p_n0x658F + 4672) = TickCount_1;
  *(_QWORD *)(p_n0x658F + 4676) = 0;
  *(_WORD *)(p_n0x658F + 4684) = 0;
  *(_QWORD *)(p_n0x658F + 4686) = 0;
  *(_WORD *)(p_n0x658F + 4694) = 0;
  *(_DWORD *)(p_n0x658F + 4696) = TickCount_1;
  *(_BYTE *)(p_n0x658F + 5000) = 0;
  j_memset((void *)(p_n0x658F + 4700), 0, 0x12Cu);
  *(_DWORD *)(p_n0x658F + 5004) = TickCount_1;
  *(_BYTE *)(p_n0x658F + 5008) = 0;
  *(_DWORD *)(p_n0x658F + 5012) = TickCount_1;
  *(_WORD *)(p_n0x658F + 5016) = 0;
  *(_BYTE *)(p_n0x658F + 5018) = 0;
  *(_WORD *)(p_n0x658F + 5020) = -1;
  *(_DWORD *)(p_n0x658F + 5032) = -1;
  *(_DWORD *)(p_n0x658F + 5036) = 0;
  *(_BYTE *)(p_n0x658F + 4660) = 0;
  v219 = *(_QWORD *)(p_n0x658F + 5048);
  if ( v219 )
  {
    EnterCriticalSection((LPCRITICAL_SECTION)(v219 + 40));
    v220 = *(_QWORD *)(v219 + 8);
    *(_DWORD *)v219 = 0;
    sub_1402ABE30(v219 + 8, v219 + 8, *(char **)(v220 + 8));
    *(_QWORD *)(v220 + 8) = v220;
    *(_QWORD *)v220 = v220;
    *(_QWORD *)(v220 + 16) = v220;
    *(_QWORD *)(v219 + 16) = 0;
    *(_DWORD *)(v219 + 24) = 0;
    if ( v219 != -32 )
      LeaveCriticalSection((LPCRITICAL_SECTION)(v219 + 40));
  }
  *(_BYTE *)(p_n0x658F + 5044) = byte_144DFA8EE;
  v221 = *(_QWORD *)(p_n0x658F + 5192);
  if ( v221 )
    sub_1402DD280(v221);
  v222 = *(_QWORD *)(p_n0x658F + 5208);
  if ( v222 )
  {
    *(_WORD *)v222 = 0;
    *(_QWORD *)(v222 + 4) = 0;
    *(_QWORD *)(v222 + 12) = 0;
    *(_DWORD *)(v222 + 20) = 1;
    *(_DWORD *)(v222 + 24) = 1;
    *(_DWORD *)(v222 + 28) = 1;
    *(_BYTE *)(v222 + 2) = 0;
    v223 = GetTickCount();
    *(_DWORD *)(v222 + 32) = 0;
    *(_DWORD *)(v222 + 80) = v223;
    *(_OWORD *)(v222 + 36) = 0;
    *(_OWORD *)(v222 + 52) = 0;
    *(_OWORD *)(v222 + 64) = 0;
    *(_QWORD *)(v222 + 88) = 0;
    *(_QWORD *)(v222 + 96) = 0;
    *(_DWORD *)(v222 + 108) = -1;
  }
  *(_DWORD *)(p_n0x658F + 5216) = TickCount_1;
  *(_DWORD *)(p_n0x658F + 5220) = TickCount_1;
  *(_DWORD *)(p_n0x658F + 5224) = TickCount_1;
  v224 = *(_QWORD *)(p_n0x658F + 5248);
  if ( v224 )
  {
    *(_WORD *)v224 = 255;
    *(_DWORD *)(v224 + 4) = 0;
    *(_OWORD *)(v224 + 8) = 0;
    *(_OWORD *)(v224 + 24) = 0;
  }
  v225 = *(_QWORD *)(p_n0x658F + 5256);
  if ( v225 )
    sub_14000EC50(v225);
  *(_BYTE *)(p_n0x658F + 5264) = 0;
  v226 = *(_BYTE **)(p_n0x658F + 5272);
  if ( v226 )
    *v226 = 0;
  *(_QWORD *)(p_n0x658F + 5280) = 0;
  *(_WORD *)(p_n0x658F + 5288) = 0;
  *(_BYTE *)(p_n0x658F + 5290) = 0;
  *(_DWORD *)(p_n0x658F + 5292) = 0;
  *(_DWORD *)(p_n0x658F + 5296) = TickCount_1;
  *(_DWORD *)(p_n0x658F + 5300) = TickCount_1;
  *(_BYTE *)(p_n0x658F + 5304) = 0;
  v227 = *(_QWORD *)(p_n0x658F + 5312);
  if ( v227 )
  {
    *(_BYTE *)v227 = 0;
    *(_WORD *)(v227 + 2) = 255;
    *(_QWORD *)(v227 + 16) = time64(nullptr);
    *(_QWORD *)(v227 + 24) = 0;
    *(_BYTE *)(v227 + 32) = 0;
    *(_BYTE *)(v227 + 1) = 0;
  }
  v228 = *(_QWORD *)(p_n0x658F + 5320);
  if ( v228 )
  {
    v229 = *(_QWORD **)(v228 + 8);
    *(_BYTE *)v228 = 0;
    v230 = (_QWORD *)v229[1];
    while ( !*((_BYTE *)v230 + 25) )
    {
      sub_140017BC0(v228 + 8, v228 + 8, v230[2]);
      v231 = v230;
      v230 = (_QWORD *)*v230;
      j_j_j_free_0(v231);
    }
    v229[1] = v229;
    *v229 = v229;
    v229[2] = v229;
    *(_QWORD *)(v228 + 16) = 0;
  }
  v232 = *(_QWORD *)(p_n0x658F + 5328);
  if ( v232 )
    sub_1401A27C0(v232);
  *(_DWORD *)(p_n0x658F + 5336) = -1;
  v233 = *(_QWORD *)(p_n0x658F + 5344);
  if ( v233 )
  {
    *(_BYTE *)v233 = 0;
    *(_DWORD *)(v233 + 4) = -1;
    *(_QWORD *)(v233 + 8) = 0;
    v234 = *(_QWORD *)(v233 + 16);
    if ( v234 != *(_QWORD *)(v233 + 24) )
      *(_QWORD *)(v233 + 24) = v234;
    *(_DWORD *)(v233 + 40) = 0;
    *(_WORD *)(v233 + 44) = 0;
    *(_QWORD *)(v233 + 48) = 0;
    *(_DWORD *)(v233 + 56) = 0;
  }
  v235 = *(_QWORD *)(p_n0x658F + 5352);
  if ( v235 )
  {
    *(_WORD *)v235 = 0;
    *(_QWORD *)(v235 + 4) = 255;
    *(_DWORD *)(v235 + 24) = GetTickCount();
    *(_DWORD *)(v235 + 12) = -1;
    *(_DWORD *)(v235 + 16) = 0;
    *(_DWORD *)(v235 + 20) = 255;
  }
  v236 = *(_QWORD *)(p_n0x658F + 5360);
  if ( v236 )
  {
    *(_BYTE *)v236 = 0;
    *(_DWORD *)(v236 + 4) = 2;
    *(_BYTE *)(v236 + 8) = 0;
    *(_DWORD *)(v236 + 12) = -1;
    *(_DWORD *)(v236 + 16) = 0;
    *(_QWORD *)(v236 + 24) = 0;
    v237 = *(_QWORD *)(v236 + 32);
    if ( v237 != *(_QWORD *)(v236 + 40) )
      *(_QWORD *)(v236 + 40) = v237;
    v238 = *(_QWORD *)(v236 + 56);
    if ( v238 != *(_QWORD *)(v236 + 64) )
      *(_QWORD *)(v236 + 64) = v238;
  }
  *(_WORD *)(p_n0x658F + 5368) = 0;
  *(_DWORD *)(p_n0x658F + 5372) = 1;
  *(_DWORD *)(p_n0x658F + 5436) = -1;
  *(_DWORD *)(p_n0x658F + 5440) = 0;
  *(_BYTE *)(p_n0x658F + 5452) = 0;
  *(_DWORD *)(p_n0x658F + 5456) = 0;
  *(_QWORD *)(p_n0x658F + 5460) = -1;
  *(_WORD *)(p_n0x658F + 5468) = 0;
  *(_QWORD *)(p_n0x658F + 5472) = 0;
  v239 = *(_QWORD *)(p_n0x658F + 5488);
  if ( v239 )
  {
    v240 = *(_QWORD **)(v239 + 56);
    *(_WORD *)v239 = 0;
    *(_DWORD *)(v239 + 4) = 0;
    v241 = (_QWORD *)v240[1];
    while ( !*((_BYTE *)v241 + 25) )
    {
      sub_1401CEAE0(v239 + 56, v239 + 56, v241[2]);
      v242 = v241;
      v241 = (_QWORD *)*v241;
      j_j_j_free_0(v242);
    }
    v240[1] = v240;
    *v240 = v240;
    v240[2] = v240;
    *(_QWORD *)(v239 + 64) = 0;
  }
  v243 = *(_QWORD *)(p_n0x658F + 5496);
  if ( v243 )
  {
    *(_BYTE *)v243 = 0;
    for ( i = 0; i < 0x212; ++i )
    {
      v245 = 324 * i;
      *(_DWORD *)(324 * i + v243 + 8) = -1;
      sub_140378DE0(324 * i + v243 + 12);
      *(_QWORD *)(v245 + v243 + 324) = 0;
    }
    *(_DWORD *)(v243 + 171728) = 0;
    *(_DWORD *)(v243 + 171736) = 5;
    *(_QWORD *)(v243 + 171744) = 1;
    *(_DWORD *)(v243 + 171740) = 100;
    *(_DWORD *)(v243 + 171732) = 2086;
  }
  *(_WORD *)(p_n0x658F + 5504) = 0;
  *(_QWORD *)(p_n0x658F + 5648) = 0;
  *(_QWORD *)(p_n0x658F + 5656) = 0;
  v246 = *(_QWORD *)(p_n0x658F + 5664);
  if ( v246 )
  {
    *(_QWORD *)(v246 + 8) = 0;
    *(_QWORD *)(v246 + 16) = 0;
    *(_QWORD *)(v246 + 24) = -1;
    *(_DWORD *)(v246 + 32) = 0;
    *(_QWORD *)(v246 + 40) = 0;
  }
  *(_QWORD *)(p_n0x658F + 5672) = 0;
  n3 = 0;
  *(_QWORD *)(p_n0x658F + 5680) = 0;
  *(_DWORD *)(p_n0x658F + 5704) = 0;
  *(_DWORD *)(p_n0x658F + 5708) = -1;
  *(_BYTE *)(p_n0x658F + 5712) = 0;
  *(_QWORD *)(p_n0x658F + 5716) = -1;
  *(_BYTE *)(p_n0x658F + 5733) = 0;
  do
  {
    v248 = (int)n3++;
    *(_BYTE *)(v248 + p_n0x658F + 5734) = 0;
    v249 = 5 * v248;
    *(_WORD *)(p_n0x658F + 2 * v248 + 5738) = 0;
    *(_QWORD *)(p_n0x658F + 2 * v249 + 5744) = 0;
    *(_WORD *)(p_n0x658F + 2 * v249 + 5752) = 0;
    *(_BYTE *)(v248 + p_n0x658F + 5774) = 0;
  }
  while ( n3 < 3 );
  *(_BYTE *)(p_n0x658F + 5777) = 0;
  v250 = *(_QWORD *)(p_n0x658F + 5784);
  if ( v250 )
  {
    *(_DWORD *)v250 = 0;
    *(_QWORD *)(v250 + 8) = 0;
    *(_QWORD *)(v250 + 16) = 0;
    *(_QWORD *)(v250 + 24) = 0;
    *(_QWORD *)(v250 + 32) = 0;
    *(_QWORD *)(v250 + 40) = 0;
    *(_QWORD *)(v250 + 48) = 0;
    *(_QWORD *)(v250 + 56) = 0;
    *(_QWORD *)(v250 + 64) = 0;
    *(_QWORD *)(v250 + 72) = 0;
    *(_QWORD *)(v250 + 80) = 0;
    *(_QWORD *)(v250 + 88) = 0;
    *(_QWORD *)(v250 + 96) = 0;
    *(_QWORD *)(v250 + 104) = 0;
    *(_QWORD *)(v250 + 112) = 0;
    *(_QWORD *)(v250 + 120) = 0;
    *(_QWORD *)(v250 + 128) = 0;
    *(_QWORD *)(v250 + 136) = 0;
    *(_QWORD *)(v250 + 144) = 0;
    *(_QWORD *)(v250 + 152) = 0;
    *(_QWORD *)(v250 + 160) = 0;
    *(_QWORD *)(v250 + 168) = 0;
  }
  *(_BYTE *)(p_n0x658F + 5792) = 0;
  v251 = *(_QWORD *)(p_n0x658F + 5800);
  if ( v251 )
  {
    LODWORD(v250) = GetTickCount();
    *(_DWORD *)v251 = v250;
    *(__m128i *)(v251 + 4) = si128;
    *(__m128i *)(v251 + 20) = si128;
    *(_QWORD *)(v251 + 36) = si128.m128i_i64[0];
  }
  return v250;
}
