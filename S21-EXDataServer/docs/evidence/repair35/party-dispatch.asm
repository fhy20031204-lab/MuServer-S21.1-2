0000000140004352 488bd3                   mov rdx, rbx
0000000140004355 e8f67b0100               call 0x14001bf50
000000014000435A e9f8030000               jmp 0x140004757
000000014000435F 803bc1                   cmp byte ptr [rbx], 0xc1
0000000140004362 750a                     jne 0x14000436e
0000000140004364 488d4303                 lea rax, [rbx + 3]
0000000140004368 4c8d7304                 lea r14, [rbx + 4]
000000014000436C eb07                     jmp 0x140004375
000000014000436E 488d4304                 lea rax, [rbx + 4]
0000000140004372 4c8bf0                   mov r14, rax
0000000140004375 0fb608                   movzx ecx, byte ptr [rax]
0000000140004378 80f918                   cmp cl, 0x18
000000014000437B 0f87d6030000             ja 0x140004757
0000000140004381 418b848cc8480000         mov eax, dword ptr [r12 + rcx*4 + 0x48c8]
0000000140004389 4903c4                   add rax, r12
000000014000438C ffe0                     jmp rax
000000014000438E 448bc6                   mov r8d, esi
0000000140004391 488bd3                   mov rdx, rbx
0000000140004394 e837dc0000               call 0x140011fd0
0000000140004399 e9b9030000               jmp 0x140004757
000000014000439E 448bc6                   mov r8d, esi
00000001400043A1 488bd3                   mov rdx, rbx
00000001400043A4 e837cb0000               call 0x140010ee0
00000001400043A9 e9a9030000               jmp 0x140004757
00000001400043AE 448bc6                   mov r8d, esi
00000001400043B1 488bd3                   mov rdx, rbx
00000001400043B4 e867d20000               call 0x140011620
00000001400043B9 e999030000               jmp 0x140004757
00000001400043BE 448bc6                   mov r8d, esi
00000001400043C1 488bd3                   mov rdx, rbx
00000001400043C4 e807ce0000               call 0x1400111d0
00000001400043C9 e989030000               jmp 0x140004757
00000001400043CE 448bc6                   mov r8d, esi
00000001400043D1 488bd3                   mov rdx, rbx
00000001400043D4 e8f7d00000               call 0x1400114d0
00000001400043D9 e979030000               jmp 0x140004757
00000001400043DE 448bc6                   mov r8d, esi
00000001400043E1 488bd3                   mov rdx, rbx
00000001400043E4 e8f7be0000               call 0x1400102e0
00000001400043E9 e969030000               jmp 0x140004757
00000001400043EE 448bc6                   mov r8d, esi
00000001400043F1 488bd3                   mov rdx, rbx
00000001400043F4 e887c60000               call 0x140010a80
00000001400043F9 e959030000               jmp 0x140004757
00000001400043FE 448bc6                   mov r8d, esi
0000000140004401 488bd3                   mov rdx, rbx
0000000140004404 e827bb0000               call 0x14000ff30
0000000140004409 e949030000               jmp 0x140004757
000000014000440E f2410f1006               movsd xmm0, qword ptr [r14]
0000000140004413 488d542448               lea rdx, [rsp + 0x48]
0000000140004418 33c0                     xor eax, eax
000000014000441A f20f11442448             movsd qword ptr [rsp + 0x48], xmm0
0000000140004420 88442452                 mov byte ptr [rsp + 0x52], al
0000000140004424 4533c0                   xor r8d, r8d
0000000140004427 410fb74608               movzx eax, word ptr [r14 + 8]
000000014000442C 6689442450               mov word ptr [rsp + 0x50], ax
0000000140004431 e85ab70000               call 0x14000fb90
0000000140004436 e91c030000               jmp 0x140004757
000000014000443B 418b36                   mov esi, dword ptr [r14]
000000014000443E 488d0d53d10200           lea rcx, [rip + 0x2d153]
0000000140004445 ff15052c0200             call qword ptr [rip + 0x22c05]
000000014000444B 488b3d26d10200           mov rdi, qword ptr [rip + 0x2d126]
0000000140004452 4885ff                   test rdi, rdi
0000000140004455 7411                     je 0x140004468
0000000140004457 397740                   cmp dword ptr [rdi + 0x40], esi
000000014000445A 741e                     je 0x14000447a
000000014000445C 488bbf38010000           mov rdi, qword ptr [rdi + 0x138]
0000000140004463 4885ff                   test rdi, rdi
0000000140004466 75ef                     jne 0x140004457
0000000140004468 488d0d29d10200           lea rcx, [rip + 0x2d129]
000000014000446F ff15e32b0200             call qword ptr [rip + 0x22be3]
0000000140004475 e9dd020000               jmp 0x140004757
000000014000447A 488d0d17d10200           lea rcx, [rip + 0x2d117]
0000000140004481 ff15d12b0200             call qword ptr [rip + 0x22bd1]
0000000140004487 4885ff                   test rdi, rdi
000000014000448A 0f84c7020000             je 0x140004757
0000000140004490 0f104308                 movups xmm0, xmmword ptr [rbx + 8]
0000000140004494 418b06                   mov eax, dword ptr [r14]
0000000140004497 4533f6                   xor r14d, r14d
000000014000449A 0f104b18                 movups xmm1, xmmword ptr [rbx + 0x18]
000000014000449E 8945c8                   mov dword ptr [rbp - 0x38], eax
00000001400044A1 0fb7838c000000           movzx eax, word ptr [rbx + 0x8c]
00000001400044A8 0f1145cc                 movups xmmword ptr [rbp - 0x34], xmm0
00000001400044AC c745c0c194a412           mov dword ptr [rbp - 0x40], 0x12a494c1
00000001400044B3 0f104328                 movups xmm0, xmmword ptr [rbx + 0x28]
00000001400044B7 66894550                 mov word ptr [rbp + 0x50], ax
00000001400044BB 0f114ddc                 movups xmmword ptr [rbp - 0x24], xmm1
00000001400044BF 0f104b38                 movups xmm1, xmmword ptr [rbx + 0x38]
00000001400044C3 0f1145ec                 movups xmmword ptr [rbp - 0x14], xmm0
00000001400044C7 0f104348                 movups xmm0, xmmword ptr [rbx + 0x48]
00000001400044CB 0f114dfc                 movups xmmword ptr [rbp - 4], xmm1
00000001400044CF 0f104b58                 movups xmm1, xmmword ptr [rbx + 0x58]
00000001400044D3 0f11450c                 movups xmmword ptr [rbp + 0xc], xmm0
00000001400044D7 0f104368                 movups xmm0, xmmword ptr [rbx + 0x68]
00000001400044DB 0f114d1c                 movups xmmword ptr [rbp + 0x1c], xmm1
00000001400044DF 0f104b74                 movups xmm1, xmmword ptr [rbx + 0x74]
00000001400044E3 0f11452c                 movups xmmword ptr [rbp + 0x2c], xmm0
00000001400044E7 f20f108384000000         movsd xmm0, qword ptr [rbx + 0x84]
00000001400044EF 8b5f3c                   mov ebx, dword ptr [rdi + 0x3c]
00000001400044F2 f20f114548               movsd qword ptr [rbp + 0x48], xmm0
00000001400044F7 0f114d38                 movups xmmword ptr [rbp + 0x38], xmm1
00000001400044FB 85db                     test ebx, ebx
00000001400044FD 0f8e54020000             jle 0x140004757
0000000140004503 0f1f4000                 nop dword ptr [rax]
0000000140004507 660f1f840000000000       nop word ptr [rax + rax]
0000000140004510 418bc6                   mov eax, r14d
0000000140004513 486bc82c                 imul rcx, rax, 0x2c
0000000140004517 837c395000               cmp dword ptr [rcx + rdi + 0x50], 0
000000014000451C 7430                     je 0x14000454e
000000014000451E 837c394c00               cmp dword ptr [rcx + rdi + 0x4c], 0
0000000140004523 7429                     je 0x14000454e
0000000140004525 8b443954                 mov eax, dword ptr [rcx + rdi + 0x54]
0000000140004529 8b54395c                 mov edx, dword ptr [rcx + rdi + 0x5c]
000000014000452D 8945c4                   mov dword ptr [rbp - 0x3c], eax
0000000140004530 8b4740                   mov eax, dword ptr [rdi + 0x40]
0000000140004533 8945c8                   mov dword ptr [rbp - 0x38], eax
0000000140004536 83fa13                   cmp edx, 0x13
0000000140004539 0f8718020000             ja 0x140004757
000000014000453F 41b994000000             mov r9d, 0x94
0000000140004545 4c8d45c0                 lea r8, [rbp - 0x40]
0000000140004549 e852f50100               call 0x140023aa0
000000014000454E 41ffc6                   inc r14d
0000000140004551 443bf3                   cmp r14d, ebx
0000000140004554 7cba                     jl 0x140004510
0000000140004556 e9fc010000               jmp 0x140004757
000000014000455B 448bc6                   mov r8d, esi
000000014000455E 488bd3                   mov rdx, rbx
0000000140004561 e88add0000               call 0x1400122f0
0000000140004566 e9ec010000               jmp 0x140004757
000000014000456B 448bc6                   mov r8d, esi
000000014000456E 488bd3                   mov rdx, rbx
0000000140004571 e8fadf0000               call 0x140012570
0000000140004576 e9dc010000               jmp 0x140004757
000000014000457B 448bc6                   mov r8d, esi
000000014000457E 488bd3                   mov rdx, rbx
0000000140004581 e83ae50000               call 0x140012ac0
0000000140004586 e9cc010000               jmp 0x140004757
000000014000458B 448bc6                   mov r8d, esi
000000014000458E 488bd3                   mov rdx, rbx
0000000140004591 e8aae90000               call 0x140012f40
0000000140004596 e9bc010000               jmp 0x140004757
000000014000459B 8b4308                   mov eax, dword ptr [rbx + 8]
000000014000459E f20f10430c               movsd xmm0, qword ptr [rbx + 0xc]
00000001400045A3 89442468                 mov dword ptr [rsp + 0x68], eax
00000001400045A7 0fb74314                 movzx eax, word ptr [rbx + 0x14]
00000001400045AB 6689442474               mov word ptr [rsp + 0x74], ax
00000001400045B0 0fb7431f                 movzx eax, word ptr [rbx + 0x1f]
00000001400045B4 668944247f               mov word ptr [rsp + 0x7f], ax
00000001400045B9 8b4324                   mov eax, dword ptr [rbx + 0x24]
00000001400045BC 894584                   mov dword ptr [rbp - 0x7c], eax
00000001400045BF 0fb64328                 movzx eax, byte ptr [rbx + 0x28]
00000001400045C3 f20f1144246c             movsd qword ptr [rsp + 0x6c], xmm0
00000001400045C9 f20f104317               movsd xmm0, qword ptr [rbx + 0x17]
00000001400045CE 488b1d0b73fd01           mov rbx, qword ptr [rip + 0x1fd730b]
00000001400045D5 c7442460c12ca418         mov dword ptr [rsp + 0x60], 0x18a42cc1
00000001400045DD c7442464ffffffff         mov dword ptr [rsp + 0x64], 0xffffffff
00000001400045E5 f20f11442477             movsd qword ptr [rsp + 0x77], xmm0
00000001400045EB 884588                   mov byte ptr [rbp - 0x78], al
00000001400045EE 4885db                   test rbx, rbx
00000001400045F1 0f8460010000             je 0x140004757
00000001400045F7 0fb67c246d               movzx edi, byte ptr [rsp + 0x6d]
00000001400045FC 0fb674246c               movzx esi, byte ptr [rsp + 0x6c]
0000000140004601 40387308                 cmp byte ptr [rbx + 8], sil
0000000140004605 488d4b08                 lea rcx, [rbx + 8]
0000000140004609 7514                     jne 0x14000461f
000000014000460B 40387b09                 cmp byte ptr [rbx + 9], dil
000000014000460F 750e                     jne 0x14000461f
0000000140004611 488d54246c               lea rdx, [rsp + 0x6c]
0000000140004616 e83f160200               call 0x140025c5a
000000014000461B 85c0                     test eax, eax
000000014000461D 7411                     je 0x140004630
000000014000461F 488b9bb8030000           mov rbx, qword ptr [rbx + 0x3b8]
0000000140004626 4885db                   test rbx, rbx
0000000140004629 75d6                     jne 0x140004601
000000014000462B e927010000               jmp 0x140004757
0000000140004630 0fb74304                 movzx eax, word ptr [rbx + 4]
0000000140004634 4c8d442460               lea r8, [rsp + 0x60]
0000000140004639 0fbf5306                 movsx edx, word ptr [rbx + 6]
000000014000463D 41b92c000000             mov r9d, 0x2c
0000000140004643 89442464                 mov dword ptr [rsp + 0x64], eax
0000000140004647 e854f40100               call 0x140023aa0
000000014000464C e906010000               jmp 0x140004757
0000000140004651 803bc1                   cmp byte ptr [rbx], 0xc1
0000000140004654 750a                     jne 0x140004660
0000000140004656 488d4303                 lea rax, [rbx + 3]
000000014000465A 488d5304                 lea rdx, [rbx + 4]
000000014000465E eb07                     jmp 0x140004667
0000000140004660 488d4304                 lea rax, [rbx + 4]
0000000140004664 488bd0                   mov rdx, rax
0000000140004667 0fb608                   movzx ecx, byte ptr [rax]
000000014000466A 85c9                     test ecx, ecx
000000014000466C 7419                     je 0x140004687
000000014000466E 83f901                   cmp ecx, 1
0000000140004671 0f85e0000000             jne 0x140004757
0000000140004677 448bc6                   mov r8d, esi
000000014000467A 488bd3                   mov rdx, rbx
000000014000467D e81e960000               call 0x14000dca0
0000000140004682 e9d0000000               jmp 0x140004757
0000000140004687 8b02                     mov eax, dword ptr [rdx]
0000000140004689 4883c313                 add rbx, 0x13
000000014000468D 488bd3                   mov rdx, rbx
0000000140004690 c7442448c10cbf00         mov dword ptr [rsp + 0x48], 0xbf0cc1
0000000140004698 8944244c                 mov dword ptr [rsp + 0x4c], eax
000000014000469C c644245000               mov byte ptr [rsp + 0x50], 0
00000001400046A1 e81a080000               call 0x140004ec0
00000001400046A6 4885c0                   test rax, rax
00000001400046A9 7520                     jne 0x1400046cb
00000001400046AB 41b920000000             mov r9d, 0x20
00000001400046B1 4c8d05a8460200           lea r8, [rip + 0x246a8]
00000001400046B8 488d1501470200           lea rdx, [rip + 0x24701]
00000001400046BF b901000000               mov ecx, 1
00000001400046C4 e8b7010200               call 0x140024880
00000001400046C9 eb43                     jmp 0x14000470e
00000001400046CB 488bd3                   mov rdx, rbx
00000001400046CE e8bdad0000               call 0x14000f490
00000001400046D3 4885c0                   test rax, rax
00000001400046D6 7420                     je 0x1400046f8
00000001400046D8 41b928000000             mov r9d, 0x28
00000001400046DE 4c8d057b460200           lea r8, [rip + 0x2467b]
00000001400046E5 488d15fc460200           lea rdx, [rip + 0x246fc]
00000001400046EC b901000000               mov ecx, 1
00000001400046F1 e88a010200               call 0x140024880
00000001400046F6 eb16                     jmp 0x14000470e
00000001400046F8 4c8bc3                   mov r8, rbx
00000001400046FB c644245001               mov byte ptr [rsp + 0x50], 1
0000000140004700 488d1509470200           lea rdx, [rip + 0x24709]
0000000140004707 33c9                     xor ecx, ecx
0000000140004709 e872010200               call 0x140024880
000000014000470E 41b90c000000             mov r9d, 0xc
0000000140004714 4c8d442448               lea r8, [rsp + 0x48]
0000000140004719 8bd6                     mov edx, esi
000000014000471B e880f30100               call 0x140023aa0
0000000140004720 eb35                     jmp 0x140004757
0000000140004722 4c8bcb                   mov r9, rbx
0000000140004725 4489742420               mov dword ptr [rsp + 0x20], r14d
000000014000472A 8bd6                     mov edx, esi
000000014000472C e89f150000               call 0x140005cd0
0000000140004731 eb24                     jmp 0x140004757
0000000140004733 803bc1                   cmp byte ptr [rbx], 0xc1
0000000140004736 7506                     jne 0x14000473e
0000000140004738 4883c303                 add rbx, 3
000000014000473C eb04                     jmp 0x140004742
000000014000473E 4883c304                 add rbx, 4
0000000140004742 440fb60b                 movzx r9d, byte ptr [rbx]
0000000140004746 488d15c3330200           lea rdx, [rip + 0x233c3]
000000014000474D b901000000               mov ecx, 1
0000000140004752 e829010200               call 0x140024880
0000000140004757 488b4d60                 mov rcx, qword ptr [rbp + 0x60]
