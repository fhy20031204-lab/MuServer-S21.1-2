# dump\GameServerU.exe SHA256 279b168f0b451ec48a85f789b548d3a9d6179e2f75d0cb6ceeef39bf2a176880
1403EB490 push rbx
1403EB492 push rsi
1403EB493 push rdi
1403EB494 push r14
1403EB496 sub rsp, 0x278
1403EB49D mov rax, qword ptr [rip + 0x4b1d5c]
1403EB4A4 xor rax, rsp
1403EB4A7 mov qword ptr [rsp + 0x260], rax
1403EB4AF movzx esi, r9b
1403EB4B3 movzx ebx, r8b
1403EB4B7 mov edi, edx
1403EB4B9 xor edx, edx
1403EB4BB mov r8d, 0x100
1403EB4C1 lea rcx, [rsp + 0x160]
1403EB4C9 call 0x1405008f0
1403EB4CE lea r14, [rsp + 0x2e8]
1403EB4D6 call 0x14017af30
1403EB4DB mov qword ptr [rsp + 0x28], r14
1403EB4E0 xor r14d, r14d
1403EB4E3 mov qword ptr [rsp + 0x20], r14
1403EB4E8 mov r9, qword ptr [rsp + 0x2e0]
1403EB4F0 mov r8d, 0x100
1403EB4F6 lea rdx, [rsp + 0x160]
1403EB4FE mov rcx, qword ptr [rax]
1403EB501 call qword ptr [rip + 0x12a5a9]
1403EB507 mov qword ptr [rsp + 0x40], r14
1403EB50C lea rcx, [rsp + 0x160]
1403EB514 call 0x14050092c
1403EB519 mov r8, rax
1403EB51C mov eax, 0xff
1403EB521 cmp r8d, eax
1403EB524 cmovg r8d, eax
1403EB528 mov byte ptr [rsp + 0x50], 0xc1
1403EB52D lea ecx, [r8 + 0x11]
1403EB531 mov byte ptr [rsp + 0x51], cl
1403EB535 mov byte ptr [rsp + 0x52], 0xd
1403EB53A mov byte ptr [rsp + 0x53], bl
1403EB53E mov byte ptr [rsp + 0x54], sil
1403EB543 movzx eax, word ptr [rsp + 0x2c8]
1403EB54B mov word ptr [rsp + 0x56], ax
1403EB550 mov eax, dword ptr [rsp + 0x2d0]
1403EB557 mov dword ptr [rsp + 0x58], eax
1403EB55B movzx eax, byte ptr [rsp + 0x2d8]
1403EB563 mov byte ptr [rsp + 0x5c], al
1403EB567 movsxd rbx, r8d
1403EB56A mov r8, rbx
1403EB56D lea rdx, [rsp + 0x160]
1403EB575 lea rcx, [rsp + 0x5d]
1403EB57A call 0x1405008e4
1403EB57F mov byte ptr [rsp + rbx + 0x5d], r14b
1403EB584 movzx r9d, byte ptr [rsp + 0x51]
1403EB58A lea r8, [rsp + 0x50]
1403EB58F mov edx, edi
1403EB591 call 0x14048e280
1403EB596 jmp 0x1403eb5c2
1403EB598 lea r8, [rip + 0x3afde9]
1403EB59F mov edx, 9
1403EB5A4 lea rcx, [rip + 0x2e78675]
1403EB5AB call 0x1403aa500
1403EB5B0 lea rdx, [rip + 0x3afe01]
1403EB5B7 mov ecx, 1
1403EB5BC call 0x1404b48b0
1403EB5C1 nop 
1403EB5C2 mov rcx, qword ptr [rsp + 0x260]
1403EB5CA xor rcx, rsp
1403EB5CD call 0x1404ffa20
1403EB5D2 add rsp, 0x278
1403EB5D9 pop r14
1403EB5DB pop rdi
1403EB5DC pop rsi
1403EB5DD pop rbx
1403EB5DE ret 
1403EB5DF int3 
