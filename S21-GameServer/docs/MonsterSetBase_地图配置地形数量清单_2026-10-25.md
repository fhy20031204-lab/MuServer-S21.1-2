# S21 MonsterSetBase 地图、配置、地形与数量清单

由 `tools/audit_monster_setbase.py` 生成。来源为传入的 S21 包 `Data` 目录；部署状态和地形状态按仓库内部署数据检查。严格 XML 解析失败的文件保留在表中，数量留空。

文件数：150；严格 XML 可解析：149；解析失败：1。

| file | map | map_name | source_bytes | source_sha256 | deployed | terrain | source_terrain | deployed_terrain | npc_rows | monster_rows | spot_rows | event_rows | ordinary_capacity | missing_monster_classes | parse_status | parse_error |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 000 - Lorencia.xml | 0 | Lorencia | 6728 | 56202cddc414958186cc3b8a8c576c37efe7002d84d743d55b3ad451dbd6ba39 | True | Terrain1.att | True | True | 30 | 0 | 9 | 0 | 320 |  | ok |  |
| 001 - Dungeon.xml | 1 | Dungeon | 37676 | 13dd5a250e4634c092d44c7e48a6f74591d30006568bb52a23eb5cb838135a4a | True | Terrain2.att | True | True | 58 | 255 | 0 | 0 | 313 |  | ok |  |
| 002 - Devias.xml | 2 | Devias | 11213 | 47eb07488ebfa63fe47700e50ecb602866a6ce930515d4c646f181093868d85d | True | Terrain3.att | True | True | 22 | 47 | 10 | 0 | 302 |  | ok |  |
| 003 - Noria.xml | 3 | Noria | 6546 | 366d3c35e10d126ff668f48c82bc06af679cc2c2ded127a47c03da42f22e7c6a | False | Terrain4.att | True | True |  |  |  |  |  |  | invalid | not well-formed (invalid token): line 11, column 101 |
| 004 - Lost Tower.xml | 4 | Losttower | 70653 | 6175b3f1e128cac75c33cdbcbb7bd3b5897432c5e7ca8a3e5d421c782ddbae77 | True | Terrain5.att | True | True | 154 | 442 | 0 | 0 | 596 |  | ok |  |
| 005 - .xml | 5 | Place of Exile | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 006 - Arena.xml | 6 | Arena | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain7.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 007 - Atlans.xml | 7 | Atlans 1~3 | 40964 | 2c3cdbffe4426ca0b982a761c8fbf5344724e11a98bcd6fb5f1388f9106b5270 | False | Terrain8.att | True | True | 0 | 337 | 0 | 0 | 337 |  | ok |  |
| 008 - Tarkan.xml | 8 | Tarkan 1~2 | 28233 | f43756b47af7775ed46c94b5ed26e5d039d5e038cd7a3dd9125989b19cf5d1ee | False | Terrain9.att | True | True | 12 | 217 | 1 | 0 | 303 |  | ok |  |
| 009 - Devil Square 1.xml | 9 | DevilSquare 1~4 | 68519 | 54297c058bd3be316965952f0cbb554d0727fef137489eb3fbb919bccb866e5f | False | Terrain10.att | True | True | 0 | 0 | 0 | 402 | 0 |  | ok |  |
| 010 - Icarus.xml | 10 | Icarus | 10891 | 65bc865872ef92a35bd4cdcbf412ecf9d11d8b0089c48c23d191074f48e6230a | False | Terrain11.att | True | True | 0 | 80 | 0 | 0 | 80 |  | ok |  |
| 011 - Blood Castle 1.xml | 11 | BloodCastle 1 | 8248 | d3c3f47815aa9bd47e99915e3ec58bf07ea42ad47d30449a8e3006c6b5bcbe42 | False | Terrain12.att | True | True | 1 | 0 | 0 | 38 | 1 |  | ok |  |
| 012 - Blood Castle 2.xml | 12 | BloodCastle 2 | 8113 | c8c52d87a42795073ad1a6bfa571b14206f7da3f39553f27252aeaece7a4cba3 | False | Terrain12.att | True | True | 1 | 0 | 0 | 37 | 1 |  | ok |  |
| 013 - Blood Castle 3.xml | 13 | BloodCastle 3 | 8962 | dcdf4738842f0198f1805a4d5328c177c83e1f53d9f4f7fcdc5692476f08c5fa | False | Terrain12.att | True | True | 1 | 0 | 0 | 42 | 1 |  | ok |  |
| 014 - Blood Castle 4.xml | 14 | BloodCastle 4 | 8301 | 9a51e21eaabf38751853f3546418b278ecff0b6bb1037cbb9fce102f53afda72 | False | Terrain12.att | True | True | 1 | 0 | 0 | 38 | 1 |  | ok |  |
| 015 - Blood Castle 5.xml | 15 | BloodCastle 5 | 7967 | f98df63e22b15c2384055ea00258106f31fadbc7ad34283e9fc4191ed9ec0f43 | False | Terrain12.att | True | True | 1 | 0 | 0 | 36 | 1 |  | ok |  |
| 016 - Blood Castle 6.xml | 16 | BloodCastle 6 | 7770 | e0a29c4941c437b11cae78bf000db31d3646f7925a6123035ce031cf52f519c9 | False | Terrain12.att | True | True | 1 | 0 | 0 | 35 | 1 |  | ok |  |
| 017 - Blood Castle 7.xml | 17 | BloodCastle 7 | 7806 | f24dd00ac2227baa28f8baa435d2caf3bded84de63c44de3e5944c4cb7ac51dc | False | Terrain12.att | True | True | 1 | 0 | 0 | 35 | 1 |  | ok |  |
| 018 - Chaos Castle 1.xml | 18 | ChaosCastle 1 | 13381 | bd462d0a0885211ac8c847182f1731cfdec0e5a6e9716fb51fb2b7dc6ece9ade | False | Terrain19.att | True | True | 0 | 0 | 0 | 99 | 0 |  | ok |  |
| 019 - Chaos Castle 2.xml | 19 | ChaosCastle 2 | 13381 | 5664ff4c56d1f84fa0d88b5916e91a8a22d7a3e171b23bdf7a3279a192d7067b | False | Terrain19.att | True | True | 0 | 0 | 0 | 99 | 0 |  | ok |  |
| 020 - Chaos Castle 3.xml | 20 | ChaosCastle 3 | 13381 | 2ad2c5fa610b0d18f6b221520ae4b43e1da6688ee888b1b5e737749dddec7a18 | False | Terrain19.att | True | True | 0 | 0 | 0 | 99 | 0 |  | ok |  |
| 021 - Chaos Castle 4.xml | 21 | ChaosCastle 4 | 13381 | 5f119c3c63f07a80e83ab3731878125b11ad7af09dcab8338d39c79ccab5dd39 | False | Terrain19.att | True | True | 0 | 0 | 0 | 99 | 0 |  | ok |  |
| 022 - Chaos Castle 5.xml | 22 | ChaosCastle 5 | 13430 | 28805e916c99ed5d5c83864d9fabe846c97758516f5e2faf65ca3a78d9519ed1 | False | Terrain19.att | True | True | 0 | 0 | 0 | 99 | 0 |  | ok |  |
| 023 - Chaos Castle 6.xml | 23 | ChaosCastle 6 | 13480 | 19fd1a00e3aed8efb8d1725ecfd53884f78880529438b6682032217450925f80 | False | Terrain19.att | True | True | 0 | 0 | 0 | 99 | 0 |  | ok |  |
| 024 - Kalima 1.xml | 24 | Kalima 1 | 8794 | 747d65abe363cec06d81215f5f7e8becad2f265835897b3c036836869ed37fb0 | False | Terrain25.att | True | True | 1 | 61 | 0 | 0 | 62 |  | ok |  |
| 025 - Kalima 2.xml | 25 | Kalima 2 | 8794 | 5703726fc91dda0036cc41a900f9d183d096baacc221929b07f8f26e6c728bca | False | Terrain25.att | True | True | 1 | 61 | 0 | 0 | 62 |  | ok |  |
| 026 - Kalima 3.xml | 26 | Kalima 3 | 8794 | 15e52ccbe47f9db0c77ee5e01f0eda543858aac65da8c4d5904015103d4998ac | False | Terrain25.att | True | True | 1 | 61 | 0 | 0 | 62 |  | ok |  |
| 027 - Kalima 4.xml | 27 | Kalima 4 | 8794 | c8e7959adb77ed23dc7087ebe3bdc0947166c393f5e27df8108aa507897c525f | False | Terrain25.att | True | True | 1 | 61 | 0 | 0 | 62 |  | ok |  |
| 028 - Kalima 5.xml | 28 | Kalima 5 | 8794 | 4310ea67bbdde087162f207688edb7f16b8fae86d605e20fdf035ac4f35abd6d | False | Terrain25.att | True | True | 1 | 61 | 0 | 0 | 62 |  | ok |  |
| 029 - Kalima 6.xml | 29 | Kalima 6 | 9597 | 57c028f634c6625cc7d0c5209162321cb02944a32c3209837d3441ed730088bb | False | Terrain25.att | True | True | 2 | 67 | 0 | 0 | 69 |  | ok |  |
| 030 - Castle Siege.xml | 30 | Valley of Loren | 2631 | 3ed8c82eaac2398dbb8699d8d9d65cecbe7fb2ff60071077103f3aee1a657a1a | False | Terrain31.att | True | True | 9 | 0 | 0 | 0 | 9 |  | ok |  |
| 031 - Land of Trials.xml | 31 | Land of Trial | 25574 | b748b010545b54b98ac3eb28a4c61133c9d18b62d3fbccbf5ad2a48bf0eb9af9 | False | Terrain32.att | True | True | 0 | 203 | 0 | 0 | 203 |  | ok |  |
| 032 - Devil Square 2.xml | 32 | Devil Square 5~7 | 72573 | 10cec510dd89f69f0f4484104e8bed2b140fbb113f0ead5790570e1b2a71b20c | False | Terrain10.att | True | True | 0 | 0 | 0 | 420 | 0 |  | ok |  |
| 033 - Aida.xml | 33 | Aida 1~2 | 32470 | eeccf7c81e21cdf02ce07a39a1c3ae22591a985701fd6dbe28a460fe5c6319eb | False | Terrain34.att | True | True | 8 | 251 | 0 | 0 | 259 |  | ok |  |
| 034 - Crywolf.xml | 34 | Crywolf (First Zone) | 23593 | bce488790be739a31f242c2c7b52ebe8f6fa01683f8af23985694541f0d1efb5 | False | Terrain35.att | False | False | 14 | 174 | 0 | 0 | 188 |  | ok |  |
| 035 - .xml | 35 | Crywolf (Second Zone) | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain36.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 036 - Kalima 7.xml | 36 | Kalima 7 | 9466 | ba4a0758379696138c5912789d30a1aacf838ded7e564d3f66633c664a1a7126 | False | Terrain25.att | True | True | 1 | 67 | 0 | 0 | 68 |  | ok |  |
| 037 - Kanturu 1.xml | 37 | Kanturu 1 2 3 | 26708 | 6cdf5893f85ae8c42ff57a1ed34829a8d1b234f46256327fe7958fbadf0947eb | False | Terrain38.att | True | True | 0 | 210 | 1 | 0 | 212 |  | ok |  |
| 038 - Kanturu 2.xml | 38 | Kanturu Relics | 12141 | e0ab3070ba735ffbed116360c4837a55aeaba54adccfea423cc2a7f146944039 | False | Terrain39.att | True | True | 1 | 90 | 0 | 0 | 91 |  | ok |  |
| 039 - Kanturu 3.xml | 39 | Kanturu (Refinery Tower) | 6097 | 76fb20bd0d9c5b962ca9edd9f6919542edb321678f202ae5475e1a703feb5459 | False | Terrain40.att | True | True | 39 | 0 | 0 | 0 | 39 |  | ok |  |
| 040 - Silent.xml | 40 | Silent Map | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain41.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 041 - Barracks.xml | 41 | BalgassBarracks | 4918 | d10e63ab25496cbe5f96e488854a7893da280abba00e58b4594c99f177a34087 | False | Terrain42.att | True | True | 1 | 28 | 0 | 0 | 29 |  | ok |  |
| 042 - Refuge.xml | 42 | BalgassRefuge | 2621 | c35040719b83d77fa23eb96aace7e938c9ba7ac084656f0864b7e0ca30a3a2cf | False | Terrain43.att | True | True | 0 | 9 | 0 | 0 | 9 |  | ok |  |
| 043 - .xml | 43 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 044 - .xml | 44 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 045 - Illusion Temple 1.xml | 45 | IllusionTemple 1 | 6300 | daeab39e661d541f47905fc5f401240a9b466ee9d22fa65154bcb061b2d3851d | False | Terrain46.att | True | True | 4 | 0 | 0 | 32 | 4 |  | ok |  |
| 046 - Illusion Temple 2.xml | 46 | IllusionTemple 2 | 6300 | 1b8f98cdc037c7ba6daeb6aa44d1ae99a2749c15745bdc418b7e6bd6245bd6c7 | False | Terrain46.att | True | True | 4 | 0 | 0 | 32 | 4 |  | ok |  |
| 047 - Illusion Temple 3.xml | 47 | IllusionTemple 3 | 6300 | df05c22cd7de1006e3280c594c90ac6b2818d45f383f85ebd630f883889cc8cb | False | Terrain46.att | True | True | 4 | 0 | 0 | 32 | 4 |  | ok |  |
| 048 - Illusion Temple 4.xml | 48 | IllusionTemple 4 | 6300 | 2314e09d006e19bb10b6c124ad7b5ebc47b2bf1aed662d65eee6d793a0c64315 | False | Terrain46.att | True | True | 4 | 0 | 0 | 32 | 4 |  | ok |  |
| 049 - Illusion Temple 5.xml | 49 | IllusionTemple 5 | 6300 | 7b76e78808bbc1f755859d78a99aa679ddd2f7675120f76ec98832c150a4919d | False | Terrain46.att | True | True | 4 | 0 | 0 | 32 | 4 |  | ok |  |
| 050 - Illusion Temple 6.xml | 50 | IllusionTemple 6 | 6300 | fd5b79a66a0e9ab504bc12f5cebca57e76a03a0e933ab25bd425543de6a6697a | False | Terrain46.att | True | True | 4 | 0 | 0 | 32 | 4 |  | ok |  |
| 051 - Elbeland.xml | 51 | Elbeland 1~3 | 22708 | 0491f009ca7c56149d724d026e95be5f41f17220b9635c2cfb88bd23a7b22f91 | False | Terrain52.att | True | True | 15 | 153 | 7 | 0 | 258 |  | ok |  |
| 052 - Blood Castle 8.xml | 52 | BloodCastle 8 | 18126 | 065d872ee51f1352b6b73213a8676ebf830abe0b26ba2e897f7fec3416c4831c | False | Terrain12.att | True | True | 1 | 0 | 0 | 95 | 1 |  | ok |  |
| 053 - Chaos Castle 7.xml | 53 | ChaosCastle 7 | 13480 | cb6ae83f09634e55ef71cfba098bdeb6f3f3967a14416f2b6c896210a128cdb3 | False | Terrain19.att | True | True | 0 | 0 | 0 | 99 | 0 |  | ok |  |
| 054 - .xml | 54 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 055 - .xml | 55 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 056 - Swamp of Calmness.xml | 56 | SwampOfCalmness | 36156 | 8f29ea9822e8d1cb822f8bf43187089a8a2f60c24925bc6be3606d6b893d9a8b | False | Terrain57.att | True | True | 12 | 282 | 0 | 0 | 294 |  | ok |  |
| 057 - Raklion 1.xml | 57 | Raklion | 16567 | 52dd60e0c94074317bcffd98e5fdd3f5d4a871dbc2398daaf9b8c7dd3e515480 | False | Terrain58.att | True | True | 6 | 120 | 0 | 0 | 126 |  | ok |  |
| 058 - Raklion 2.xml | 58 | RaklionBoss | 3431 | 1d7fd8714eca8258f30b1992f2bb879236795fa162aa55f1aed832af9b901392 | False | Terrain59.att | True | True | 0 | 0 | 0 | 16 | 0 |  | ok |  |
| 059 - .xml | 59 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 060 - .xml | 60 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 061 - .xml | 61 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 062 - Santa Town.xml | 62 | Santa Village | 2584 | 42ddd2c8b9af559d64683d25f27f92ec3cfd10d7835e8171558a14bd7b9f5865 | False | Terrain63.att | True | True | 9 | 0 | 0 | 0 | 9 |  | ok |  |
| 063 - Vulcanus.xml | 63 | Vulcanus | 32619 | bfbc0c2d79cd0d6691a5f596724cfa8d02c9cd8786ccdd5d61c34c941ce5ed77 | False | Terrain64.att | True | True | 1 | 230 | 15 | 0 | 266 |  | ok |  |
| 064 - Duel Arena.xml | 64 | Duel Arena | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain65.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 065 - Double Goer 1.xml | 65 | Doppelganger 1 | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain66.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 066 - Double Goer 2.xml | 66 | Doppelganger 2 | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain67.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 067 - Double Goer 3.xml | 67 | Doppelganger 3 | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain68.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 068 - Double Goer 4.xml | 68 | Doppelganger 4 | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain69.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 069 - Imperial Guardian 1.xml | 69 | ImperialGuardian 1 | 6157 | 446917e5ca2d977d918c37e6584b6b1e9ab0f784526431efab52089f3fbb7e43 | False | Terrain70.att | True | True | 0 | 0 | 0 | 42 | 0 |  | ok |  |
| 070 - Imperial Guardian 2.xml | 70 | ImperialGuardian 2 | 5703 | deda398725286eebc4acf00a45227b4afe000faed81f47c4581dfc1eb69ac618 | False | Terrain71.att | True | True | 0 | 0 | 0 | 38 | 0 |  | ok |  |
| 071 - Imperial Guardian 3.xml | 71 | ImperialGuardian 3 | 5967 | 40ffe4f70588f78f4074210949c1b10612432f6ce668dc4ffe66cc145d8b1239 | False | Terrain72.att | True | True | 0 | 0 | 0 | 40 | 0 |  | ok |  |
| 072 - Imperial Guardian 4.xml | 72 | ImperialGuardian 4 | 5175 | de50a67b11d268a3699945e5a79c9279088101944e8ef551692559a69d53e673 | False | Terrain73.att | True | True | 0 | 0 | 0 | 33 | 0 |  | ok |  |
| 073 - .xml | 73 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 074 - .xml | 74 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 075 - .xml | 75 |  | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False |  | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 076 - .xml | 76 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 077 - .xml | 77 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 078 - .xml | 78 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 079 - Loren Market.xml | 79 | Loren Market | 5650 | a85b2e27e5dc60b7ef8f77ab2f6d9daf5e6b11afa1627ea63cabfa7753c02e00 | False | Terrain80.att | True | True | 34 | 0 | 0 | 0 | 34 |  | ok |  |
| 080 - Karutan 1.xml | 80 | Karutan 1 | 17043 | c24aba54c4046f39c9c1459e08b1deb211ae274852b54edcbb8faf2b0dee925d | False | Terrain81.att | True | True | 5 | 123 | 0 | 0 | 128 |  | ok |  |
| 081 - Karutan 2.xml | 81 | Karutan 2 | 16723 | dfbe23be85c8a944533c036c7c94ea52cc20f5ff65d5922015089eb6ba1ee201 | False | Terrain82.att | True | True | 0 | 133 | 0 | 0 | 133 |  | ok |  |
| 082 - Double Goer Renew 1.xml | 82 | Doppelganger_Renewal | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain83.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 083 - Double Goer Renew 2.xml | 83 | Doppelganger_Renewal | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain83.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 084 - Double Goer Renew 3.xml | 84 | Doppelganger_Renewal | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain83.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 085 - Double Goer Renew 4.xml | 85 | Doppelganger_Renewal | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain83.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 086 - Double Goer Renew 5.xml | 86 | Doppelganger_Renewal | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain83.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 087 - Double Goer Renew 6.xml | 87 | Doppelganger_Renewal | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain83.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 088 - Double Goer Renew 7.xml | 88 | Doppelganger_Renewal | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain83.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 089 - Double Goer Renew 8.xml | 89 | Doppelganger_Renewal | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain83.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 090 - Double Goer Renew 9.xml | 90 | Doppelganger_Renewal | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain83.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 091 - Acheron 1.xml | 91 | Acheron1 | 39710 | b01ecafa0ff2e224f37a74606dfd710c9b5c15ef526e59f691f4d3284da01ad2 | False | Terrain92.att | True | True | 4 | 0 | 232 | 0 | 236 |  | ok |  |
| 092 - Acheron 2.xml | 92 | Acheron2 | 1687 | 30e95fd986e941a1cc07fb338d011aa290b8602246af97de60e7e632dd272df1 | False | Terrain92.att | True | True | 1 | 0 | 0 | 0 | 1 |  | ok |  |
| 093 - .xml | 93 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 094 - .xml | 94 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 095 - Deventer 1.xml | 95 | Debenter 1 | 21684 | 356cc2e1673b9bfdd037c0b58a9c07bede102b817270a4d704af3237c1acec36 | False | Terrain96.att | True | True | 0 | 0 | 120 | 0 | 120 |  | ok |  |
| 096 - Deventer 2.xml | 96 | Debenter 2 | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain96.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 097 - Chaos Castle Final.xml | 97 | ChaosCastleFinal | 13555 | 8e7e7a514d10aeaa4bedcdf9da0a8579d08523d199bd7be7a67889cc5860ce41 | False | Terrain19.att | True | True | 0 | 0 | 0 | 99 | 0 |  | ok |  |
| 098 - Illusion Temple Final 1.xml | 98 | IllussionTempleLeague 1 | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain99.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 099 - Illusion Temple Final 2.xml | 99 | IllussionTempleLeague 2 | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain99.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 100 - Urk Mountain 1.xml | 100 | UrkMontain1 | 36319 | ad38f5fa2f283b90c7c602ab15a8c2721dcad0c2a064168ef68cb260067e9358 | False | Terrain101.att | True | True | 0 | 0 | 211 | 0 | 211 |  | ok |  |
| 101 - Urk Mountain 2.xml | 101 | UrkMontain2 | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain101.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 102 - Devil Square Final.xml | 102 | TormentedSquare Final | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain103.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 103 - .xml | 103 | TormentedSquare 1 | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain103.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 104 - .xml | 104 | TormentedSquare 2 | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain103.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 105 - .xml | 105 | TormentedSquare 3 | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain103.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 106 - .xml | 106 | TormentedSquare 4 | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain103.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 107 - .xml | 107 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 108 - .xml | 108 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 109 - .xml | 109 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 110 - Nars.xml | 110 | Nars | 13084 | 26e7e1db77f1b304429d1716db62e123063cbb3bcd2f3e1a3a2a1dbd8c61b22c | False | Terrain111.att | True | True | 0 | 0 | 69 | 0 | 126 |  | ok |  |
| 111 - .xml | 111 | none | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | TerrainNull.att | False | False | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 112 - Ferea.xml | 112 | Ferea | 18658 | e9c7fcf0578d06f119ed3031d675f5e754cd13b19810dda29ef5ace0375f5c5b | False | Terrain113.att | True | True | 0 | 0 | 107 | 0 | 362 |  | ok |  |
| 113 - Nixies Lake.xml | 113 | NixieLake | 17409 | 7b74ff473aa17c02e134fe76a8179c2ce253278b048bc1d1c7e4e7169e91700e | False | Terrain114.att | True | True | 1 | 0 | 103 | 0 | 336 |  | ok |  |
| 114 - Instance Zone.xml | 114 | QuestZoneEntrance | 2071 | 16b42a0729e36e71195e04d75f8e2e2d0dc36ea1e448b48b2d577b2d8c69651a | False | Terrain115.att | True | True | 4 | 0 | 0 | 0 | 4 |  | ok |  |
| 115 - Labyrinth of Dimensions.xml | 115 | Labyrinth | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain116.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 116 - Deep Dungeon 1.xml | 116 | DeepDungeon 1 | 28303 | e812f3c85709764fd0089cbbdd6bc0f33f6528bbe66e892ef573c27ecb04a785 | False | Terrain117.att | True | True | 0 | 114 | 71 | 0 | 340 |  | ok |  |
| 117 - Deep Dungeon 2.xml | 117 | DeepDungeon 2 | 25049 | 9f5219570221890de972b3361a01333dcfa204d6e0e15df5e0417c8f2db3f406 | False | Terrain118.att | True | True | 0 | 104 | 62 | 0 | 297 |  | ok |  |
| 118 - Deep Dungeon 3.xml | 118 | DeepDungeon 3 | 29934 | 40998fc09ca18bc61ce55456eb128d5afbca4d98754d4ab1974eb80dfa29692b | False | Terrain119.att | True | True | 0 | 108 | 82 | 0 | 330 |  | ok |  |
| 119 - Deep Dungeon 4.xml | 119 | DeepDungeon 4 | 23399 | 5d428488fa64712bab2c52c7d67aa0537fa6836592034f36fc827299064bbbdb | False | Terrain120.att | True | True | 0 | 90 | 58 | 0 | 272 |  | ok |  |
| 120 - Deep Dungeon 5.xml | 120 | DeepDungeon 5 | 51322 | 89885ea75b9d17a8f9225d6a903a6deb10ee331360b1aaec59036bcc44940ce2 | False | Terrain121.att | True | True | 0 | 188 | 139 | 0 | 637 |  | ok |  |
| 121 - Trial Area.xml | 121 | 4thQuest | 1579 | a01a99f77d8375c879005d3be4df6b4e15f71a50d676eda85fa655d9ef2abe2b | False | Terrain122.att | True | True | 0 | 0 | 0 | 0 | 0 |  | ok |  |
| 122 - Swamp of Darkness.xml | 122 | SwampOfDarkness | 39148 | b91e5ec0bc2fb643fc7195537d232dfa64a2a57fd287041bf8792feb8bd6e3e5 | False | Terrain123.att | True | True | 0 | 235 | 65 | 0 | 527 |  | ok |  |
| 123 - Cubera Mine 1.xml | 123 | KuberaMine 1 | 8535 | 6eab7e0f11562c0fe0b3ddcbf76ed3cc9b81499514397bac454f0e043c970770 | False | Terrain124.att | True | True | 9 | 28 | 12 | 0 | 148 |  | ok |  |
| 123 - Kubera Mine 1.xml | 123 | KuberaMine 1 | 9464 | 711a0f295dce753e276d8312ad32fd3c274f1a60252b00a6d6efa30b2c90e347 | False | Terrain124.att | True | True | 9 | 28 | 22 | 0 | 95 |  | ok |  |
| 124 - .xml | 124 | KuberaMine 2 | 8095 | e7c34302a1901feee1253138898d47abc5c389bb09fad20346c87ef144aceade | False | Terrain124.att | True | True | 0 | 26 | 22 | 0 | 84 |  | ok |  |
| 124 - Cubera Mine 2.xml | 124 | KuberaMine 2 | 7398 | 97d5a9b5ea1434a0922d197068b523d13b564a7bc0bdda643bdbb1a8534f6c10 | False | Terrain124.att | True | True | 0 | 28 | 12 | 0 | 139 |  | ok |  |
| 125 - Cubera Mine 3.xml | 125 | KuberaMine 3 | 7398 | 9bd667e3879ccdfcd59e1ef397bd2696ba01f7684107a48f24b6a7af3713f9a2 | False | Terrain124.att | True | True | 0 | 28 | 12 | 0 | 139 |  | ok |  |
| 125 - Kubera Mine 2.xml | 125 | KuberaMine 3 | 8330 | 842949418949ff7fd4169330714bd3e702d085e3230d9191a890ab03c370afa2 | False | Terrain124.att | True | True | 0 | 28 | 22 | 0 | 86 |  | ok |  |
| 126 - Cubera Mine 4.xml | 126 | KuberaMine 4 | 7398 | 7e75bfb2dc3becf270cbd692d0a582384121665b0f1a49990446a17b44937317 | False | Terrain124.att | True | True | 0 | 28 | 12 | 0 | 139 |  | ok |  |
| 126 - Kubera Mine 3.xml | 126 | KuberaMine 4 | 8330 | 6e9eee58f7679d4c321dc829717c78704c9858c296a6c5bf6c514fc90c2d62b1 | False | Terrain124.att | True | True | 0 | 28 | 22 | 0 | 86 |  | ok |  |
| 127 - Cubera Mine 5.xml | 127 | KuberaMine 5 | 7398 | 9940d410dee2c1ec6fb7c0e64c7ec244545623d29306f5be01e592f74e5f8f19 | False | Terrain124.att | True | True | 0 | 28 | 12 | 0 | 139 |  | ok |  |
| 127 - Kubera Mine 4.xml | 127 | KuberaMine 5 | 8330 | 021cbef3295198b4015f5b2df75d1c430aa9438f858f891b8d367ef34f3fae01 | False | Terrain124.att | True | True | 0 | 28 | 22 | 0 | 86 |  | ok |  |
| 128 - Atlans Abyss 1.xml | 128 | AbyssOfAtlas 1 | 37816 | a12b56f48da150b671e07c9521cd503a6eca7c83e625385c05df7949de246961 | False | Terrain129.att | True | True | 0 | 341 | 0 | 0 | 341 |  | ok |  |
| 129 - Atlans Abyss 2.xml | 129 | AbyssOfAtlas 2 | 32827 | a25d71f930f8fc7863d155fe6a078a942a621ff920e4331fe88619d669348328 | False | Terrain130.att | True | True | 0 | 294 | 0 | 0 | 294 |  | ok |  |
| 130 - Atlans Abyss 3.xml | 130 | AbyssOfAtlas 3 | 49636 | ce95506acb3e96f54c5da93d2324e1f7372a39594a27acdb0e58499f283375c4 | False | Terrain131.att | True | True | 16 | 434 | 0 | 0 | 450 |  | ok |  |
| 131 - Scorched Canyon.xml | 131 | ScorchedCanyon | 45787 | 3a0bebf3ee6be252777a4f1ab5dfa2cd61883ac78385d41a5e470b12adc95115 | False | Terrain132.att | True | True | 5 | 412 | 0 | 0 | 417 |  | ok |  |
| 132 - Crimson Icarus.xml | 132 | Crimson Icarus | 47361 | c302db4f4786a4edfc121acff3f02484cc433fc1c0e2c42da51e407ebd87a8be | False | Terrain133.att | True | True | 5 | 337 | 0 | 0 | 342 |  | ok |  |
| 133 - Arenil Temple.xml | 133 | Arenil Temple | 6512 | 3a06a313957de0701e6d85b6d3404184cdd4b4c3b9bcfea90df649c1c6ddb72f | False | Terrain134.att | True | True | 0 | 0 | 30 | 0 | 600 |  | ok |  |
| 134 - Ashen Aida.xml | 134 | Gray Aida | 16147 | 856685750da779b51c9cd009b6db18acf3fd44a413bbc46624e15266e2669289 | False | Terrain135.att | True | True | 0 | 60 | 40 | 0 | 164 |  | ok |  |
| 135 - Old Kethotum.xml | 135 | Old Kethotun | 35467 | 23ba6c4024e356d7e805622649f4fc8bbf2cca3aed8580e8375dae6dfcf9093b | False | Terrain136.att | True | True | 1 | 238 | 21 | 0 | 282 |  | ok |  |
| 136 - Blaze Kethhotum.xml | 136 | Burning Kethotun | 37477 | e74a35ce17a583e380f9daa27e5f54e2211f25a8a3adee0b3c96d6f1caf8aa51 | False | Terrain137.att | True | True | 1 | 252 | 27 | 0 | 301 |  | ok |  |
| 137 - Kanturu Under Area.xml | 137 | Kanturu Underground | 41939 | c38a92fc704ff8105d583dce1f07f82241de7b55d41a3b4ca7a6fb6d6ce8690a | False | Terrain138.att | True | True | 5 | 179 | 108 | 0 | 411 |  | ok |  |
| 138 - Ignis Volcano.xml | 138 | Ignis Volcano | 27420 | 1d27584e0f0370b17e4056e6e4d57ca4ee8177819519911594b0fd8e5e53b534 | False | Terrain139.att | True | True | 0 | 207 | 0 | 0 | 207 |  | ok |  |
| 139 - Boss Battle Together.xml | 139 | Boss Battle | 401 | a7aaddfbd0c1428043785631338c35336ba1050fb2b2a4315c253de2840819d2 | False | Terrain140.att | True | True | 2 | 0 | 0 | 0 | 2 |  | ok |  |
| 140 - Blood Tarkan.xml | 140 | Gore Tarkan | 16073 | 60bbf4b68fbb10dfb385893f9863864b849a3f326400bd98944a2d9feea86848 | False | Terrain141.att | True | True | 7 | 59 | 45 | 0 | 256 |  | ok |  |
| 141 - Tormenta Island.xml | 141 | Tormenta Island | 27745 | 561f5508961bf27945003ded8c6cc1bd9d2b39392c28745a57611266e98de658 | False | Terrain142.att | True | True | 5 | 90 | 100 | 0 | 313 |  | ok |  |
| 142 - Twisted Karutan.xml | 142 | Twister Karutan | 30654 | 3fd175c862cd0e472c36c4a1626b3de088c968cd75d0d35c678b82ce4d20c006 | False | Terrain143.att | True | True | 10 | 87 | 105 | 0 | 320 |  | ok |  |
| 143 - Kardamahal UnderGround Temple.xml | 143 | Kardamahal Underground Temple | 38205 | 4ef003e639cbe02ab6afa223d54caf27ca0b0d351f65f7a4b1db8398d4e5b2c4 | False | Terrain144.att | True | True | 0 | 192 | 96 | 0 | 384 |  | ok |  |
| 144 - Swamp of Doom.xml | 144 | Swamp of Doom | 12684 | fd6d6e642822dfa2cfdd89156746f3f0bb8050e88932c5d32ddbf24f71fca90c | False | Terrain145.att | True | True | 0 | 46 | 39 | 0 | 124 |  | ok |  |
