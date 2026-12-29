00000001400121C8 450fb6ff                 movzx r15d, r15b
00000001400121CC 418d4f01                 lea ecx, [r15 + 1]
00000001400121D0 0fb7464e                 movzx eax, word ptr [rsi + 0x4e]
00000001400121D4 6689442468               mov word ptr [rsp + 0x68], ax
00000001400121D9 0fb6464c                 movzx eax, byte ptr [rsi + 0x4c]
00000001400121DD 88442460                 mov byte ptr [rsp + 0x60], al
00000001400121E1 0fb74646                 movzx eax, word ptr [rsi + 0x46]
00000001400121E5 6689442458               mov word ptr [rsp + 0x58], ax
00000001400121EA 0fb6464b                 movzx eax, byte ptr [rsi + 0x4b]
00000001400121EE 88442450                 mov byte ptr [rsp + 0x50], al
00000001400121F2 894c2448                 mov dword ptr [rsp + 0x48], ecx
00000001400121F6 0fb6464a                 movzx eax, byte ptr [rsi + 0x4a]
00000001400121FA 88442440                 mov byte ptr [rsp + 0x40], al
00000001400121FE 0fb64648                 movzx eax, byte ptr [rsi + 0x48]
0000000140012202 88442438                 mov byte ptr [rsp + 0x38], al
0000000140012206 0fb64649                 movzx eax, byte ptr [rsi + 0x49]
000000014001220A 88442430                 mov byte ptr [rsp + 0x30], al
000000014001220E 0fb74644                 movzx eax, word ptr [rsi + 0x44]
0000000140012212 6689442428               mov word ptr [rsp + 0x28], ax
0000000140012217 0fb74642                 movzx eax, word ptr [rsi + 0x42]
000000014001221B 6689442420               mov word ptr [rsp + 0x20], ax
0000000140012220 4c8d4d0f                 lea r9, [rbp + 0xf]
0000000140012224 4c8bc3                   mov r8, rbx
0000000140012227 488d55ff                 lea rdx, [rbp - 1]
000000014001222B e840250000               call 0x140014770
0000000140012230 83f801                   cmp eax, 1
0000000140012233 7e04                     jle 0x140012239
0000000140012235 8bc7                     mov eax, edi
0000000140012237 eb36                     jmp 0x14001226f
0000000140012239 0fb74e46                 movzx ecx, word ptr [rsi + 0x46]
000000014001223D 0fb6464c                 movzx eax, byte ptr [rsi + 0x4c]
0000000140012241 88442438                 mov byte ptr [rsp + 0x38], al
0000000140012245 894c2430                 mov dword ptr [rsp + 0x30], ecx
0000000140012249 488d45ff                 lea rax, [rbp - 1]
000000014001224D 4889442420               mov qword ptr [rsp + 0x20], rax
0000000140012252 448b4e04                 mov r9d, dword ptr [rsi + 4]
0000000140012256 458bc6                   mov r8d, r14d
0000000140012259 418bd7                   mov edx, r15d
000000014001225C e8ffc6ffff               call 0x14000e960
0000000140012261 4533c0                   xor r8d, r8d
0000000140012264 488d55ff                 lea rdx, [rbp - 1]
0000000140012268 e823d9ffff               call 0x14000fb90
000000014001226D 33c0                     xor eax, eax
000000014001226F c745efc10ca400           mov dword ptr [rbp - 0x11], 0xa40cc1
