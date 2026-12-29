_QWORD *__fastcall sub_140275040(__int64 a1)
{
  _QWORD *v1; // rax
  _QWORD *result; // rax
  __m128i si128; // xmm0
  unsigned __int64 n0x14; // r8
  __int64 v5; // rdx

  v1 = (_QWORD *)(a1 + 8);
  *(_BYTE *)a1 = 0;
  *(_QWORD *)(a1 + 24) = 0;
  if ( *(_QWORD *)(a1 + 32) > 0xFu )
    v1 = (_QWORD *)*v1;
  *(_BYTE *)v1 = 0;
  result = (_QWORD *)(a1 + 40);
  *(_QWORD *)(a1 + 56) = 0;
  if ( *(_QWORD *)(a1 + 64) > 0xFu )
    result = (_QWORD *)*result;
  si128 = _mm_load_si128(xmmword_14083FD90);
  n0x14 = 0;
  *(_BYTE *)result = 0;
  *(_BYTE *)(a1 + 72) = 0;
  do
  {
    v5 = 800 * n0x14;
    *(_DWORD *)(v5 + a1 + 80) = -1;
    *(__m128i *)(a1 + v5 + 84) = si128;
    *(__m128i *)(a1 + v5 + 100) = si128;
    *(__m128i *)(a1 + v5 + 116) = si128;
    *(__m128i *)(a1 + v5 + 132) = si128;
    *(__m128i *)(a1 + v5 + 148) = si128;
    *(__m128i *)(a1 + v5 + 164) = si128;
    *(__m128i *)(a1 + v5 + 180) = si128;
    *(__m128i *)(a1 + v5 + 193) = si128;
    *(_QWORD *)(v5 + a1 + 212) = 0;
    *(_DWORD *)(v5 + a1 + 220) = 0;
    *(_WORD *)(a1 + v5 + 224) = -1;
    *(_DWORD *)(a1 + v5 + 226) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 230) = -256;
    *(_DWORD *)(a1 + v5 + 238) = -1;
    *(_WORD *)(a1 + v5 + 242) = -1;
    *(_DWORD *)(a1 + v5 + 244) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 248) = -256;
    *(_DWORD *)(a1 + v5 + 256) = -1;
    *(_WORD *)(a1 + v5 + 260) = -1;
    *(_DWORD *)(a1 + v5 + 262) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 266) = -256;
    *(_DWORD *)(a1 + v5 + 274) = -1;
    *(_WORD *)(a1 + v5 + 278) = -1;
    *(_DWORD *)(a1 + v5 + 280) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 284) = -256;
    *(_DWORD *)(a1 + v5 + 292) = -1;
    *(_WORD *)(a1 + v5 + 296) = -1;
    *(_DWORD *)(a1 + v5 + 298) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 302) = -256;
    *(_DWORD *)(a1 + v5 + 310) = -1;
    *(_WORD *)(a1 + v5 + 314) = -1;
    *(_DWORD *)(a1 + v5 + 316) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 320) = -256;
    *(_DWORD *)(a1 + v5 + 328) = -1;
    *(_WORD *)(a1 + v5 + 332) = -1;
    *(_DWORD *)(a1 + v5 + 334) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 338) = -256;
    *(_DWORD *)(a1 + v5 + 346) = -1;
    *(_WORD *)(a1 + v5 + 350) = -1;
    *(_DWORD *)(a1 + v5 + 352) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 356) = -256;
    *(_DWORD *)(a1 + v5 + 364) = -1;
    *(_WORD *)(v5 + a1 + 368) = -1;
    *(_DWORD *)(v5 + a1 + 370) = 0x1FFFFFF;
    *(_QWORD *)(v5 + a1 + 374) = -256;
    *(_DWORD *)(v5 + a1 + 382) = -1;
    *(_WORD *)(a1 + v5 + 386) = -1;
    *(_DWORD *)(a1 + v5 + 388) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 392) = -256;
    *(_DWORD *)(a1 + v5 + 400) = -1;
    *(_WORD *)(a1 + v5 + 404) = -1;
    *(_DWORD *)(a1 + v5 + 406) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 410) = -256;
    *(_DWORD *)(a1 + v5 + 418) = -1;
    *(_WORD *)(a1 + v5 + 422) = -1;
    *(_DWORD *)(a1 + v5 + 424) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 428) = -256;
    *(_DWORD *)(a1 + v5 + 436) = -1;
    *(_WORD *)(a1 + v5 + 440) = -1;
    *(_DWORD *)(a1 + v5 + 442) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 446) = -256;
    *(_DWORD *)(a1 + v5 + 454) = -1;
    *(_WORD *)(a1 + v5 + 458) = -1;
    *(_DWORD *)(a1 + v5 + 460) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 464) = -256;
    *(_DWORD *)(a1 + v5 + 472) = -1;
    *(_WORD *)(v5 + a1 + 476) = -1;
    *(_DWORD *)(v5 + a1 + 478) = 0x1FFFFFF;
    *(_QWORD *)(v5 + a1 + 482) = -256;
    *(_DWORD *)(v5 + a1 + 490) = -1;
    *(_WORD *)(a1 + v5 + 494) = -1;
    *(_DWORD *)(a1 + v5 + 496) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 500) = -256;
    *(_DWORD *)(a1 + v5 + 508) = -1;
    *(_WORD *)(a1 + v5 + 512) = -1;
    *(_DWORD *)(a1 + v5 + 514) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 518) = -256;
    *(_DWORD *)(a1 + v5 + 526) = -1;
    *(_WORD *)(a1 + v5 + 530) = -1;
    *(_DWORD *)(a1 + v5 + 532) = 0x1FFFFFF;
    ++n0x14;
    *(_QWORD *)(a1 + v5 + 536) = -256;
    *(_DWORD *)(a1 + v5 + 544) = -1;
    *(_WORD *)(a1 + v5 + 548) = -1;
    *(_DWORD *)(a1 + v5 + 550) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 554) = -256;
    *(_DWORD *)(a1 + v5 + 562) = -1;
    *(_WORD *)(a1 + v5 + 566) = -1;
    *(_DWORD *)(a1 + v5 + 568) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 572) = -256;
    *(_DWORD *)(a1 + v5 + 580) = -1;
    *(_WORD *)(a1 + v5 + 584) = -1;
    *(_DWORD *)(a1 + v5 + 586) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 590) = -256;
    *(_DWORD *)(a1 + v5 + 598) = -1;
    *(_WORD *)(a1 + v5 + 602) = -1;
    *(_DWORD *)(a1 + v5 + 604) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 608) = -256;
    *(_DWORD *)(a1 + v5 + 616) = -1;
    *(_WORD *)(a1 + v5 + 620) = -1;
    *(_DWORD *)(a1 + v5 + 622) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 626) = -256;
    *(_DWORD *)(a1 + v5 + 634) = -1;
    *(_WORD *)(a1 + v5 + 638) = -1;
    *(_DWORD *)(a1 + v5 + 640) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 644) = -256;
    *(_DWORD *)(a1 + v5 + 652) = -1;
    *(_WORD *)(a1 + v5 + 656) = -1;
    *(_DWORD *)(a1 + v5 + 658) = 0x1FFFFFF;
    *(_QWORD *)(a1 + v5 + 662) = -256;
    *(_DWORD *)(a1 + v5 + 670) = -1;
  }
  while ( n0x14 < 0x14 );
  *(_BYTE *)(a1 + 16080) = 0;
  return result;
}
