# Historical prototype, kept as the reference for the port: it patched copies of the executable
# on disk (fixed addresses, code caves in .text padding, a new .grass section) for four FOV levels.
# Superseded by the in-memory engine in src/core; paths below are the original author's machine.
import pefile, capstone, struct, shutil, os, hashlib, sys
BASE=0x400000
CLEAN='F:/CMR4-backup-mod/FOV-senza-distanza'; OUT='F:/CMR4/FOV'; BAK='F:/CMR4-backup-mod/FOV-split-orizzontale'
NAMES=['cmr4_fov_originale.exe','cmr4_fov_169.exe','cmr4_fov_1610.exe','cmr4_fov_43.exe']
# ---- parametri ----
GRASS_R=240.0; K_OBJ=0.5; M_MID=1.5
N_TOTAL=4020; N_FAR=4000; N_INST=4000
# split 2 giocatori verticale: zoom per meta' f=(4/3)/aspetto equivalente della variante -> 63.2 gradi verticali ovunque
SPLIT_F={'cmr4_fov_originale.exe':(4/3)/(3440/1440),'cmr4_fov_169.exe':(4/3)/(16/9),'cmr4_fov_1610.exe':(4/3)/1.6,'cmr4_fov_43.exe':1.0}
# chiamate a 0x406560 (modalita' TV Xbox) nel codice solo-multigiocatore da forzare a 2 (= variante split verticale)
# 0x48b10b layout HUD 2 giocatori = indice 2 (OSD verticale Xbox); 0x48c002 tempo centrato in alto; 0x48ba34 parziali G1 sx / G2 dx
SPLIT_TV_SITES=[0x47442d,0x4694fc,0x4d43dc,0x4886e1,0x488930,0x48b10b,0x48c002,0x48ba34]
SPLIT_BAR_END=1093   # fine barra avanzamento nel layout verticale (era 586): simmetrica su 3440 px
CAVE=0x569e00    # padding finale di .text
# ---- layout ----
SEC_RVA=0x8b7000; SEC_VA=BASE+SEC_RVA; SEC_SIZE=0xa0000
ZONES=SEC_VA; FAR=0xd35000; IDX=0xd41000; PTR=0xd45000; FLAG1=0xd49000; FLAG2=0xd4a000; INST=0xd4b000
CONST=0x57d300   # slack di .rdata
C_R, C_K, C_M, C_F, C_2F = CONST, CONST+4, CONST+8, CONST+12, CONST+16
chk=[(ZONES,0x80*N_TOTAL,FAR),(FAR,12*N_FAR,IDX),(IDX,4*N_TOTAL,PTR),(PTR,4*N_TOTAL,FLAG1),(FLAG1,N_TOTAL,FLAG2),(FLAG2,N_TOTAL,INST),(INST,8*N_INST,SEC_VA+SEC_SIZE)]
for a,sz,nxt in chk: assert a+sz<=nxt,(hex(a),sz,hex(nxt))
d32=lambda v: struct.pack('<I',v); f32=lambda v: struct.pack('<f',v)
os.makedirs(BAK,exist_ok=True)
for n in NAMES:
    if not os.path.exists(f'{BAK}/{n}'): shutil.copyfile(f'{OUT}/{n}',f'{BAK}/{n}')
md=capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)

# ---- split a 3 giocatori in 3 colonne verticali ----
NPL=0x41ef50; SCRW=0x517a90; SCRH=0x517ac0; VP_CREATE=0x535780; VP_SET=0x5350b0; VP_SETARGS=0x535010
VP3=0xd53000; RECT3=0xd53010            # globali nella .grass (bss, dopo le istanze)
assert INST+8*N_INST<=VP3 and RECT3+48<=SEC_VA+SEC_SIZE
C_3F, C_T1, C_T2 = CONST+20, CONST+24, CONST+28
LAYOUT3=0x57d400                          # layout HUD multigiocatore per colonne (copia del layout verticale)
CAVE3=0x569e34
H=bytes.fromhex
def asm(base, items):
    """items: bytes | ('call'|'jmp', tgt) | ('jcc', 0x8?, tgt) | ('L', nome); tgt = indirizzo o etichetta. Codifiche a lunghezza fissa."""
    labels={}
    for _ in range(2):
        out=b''
        for it in items:
            if isinstance(it,bytes): out+=it; continue
            if it[0]=='L': labels[it[1]]=base+len(out); continue
            tgt=it[-1]; t=labels.get(tgt,0) if isinstance(tgt,str) else tgt
            if it[0] in ('call','jmp'): out+=(b'\xe8' if it[0]=='call' else b'\xe9')+struct.pack('<i',t-(base+len(out)+5))
            elif it[0]=='j8':                                  # salto corto: ('j8', opcode 7x/eb, etichetta)
                r=t-(base+len(out)+2); assert _==0 or -128<=r<128, r; out+=bytes([it[1]])+struct.pack('<b',max(-128,min(127,r)))
            else: out+=bytes([0x0f,it[1]])+struct.pack('<i',t-(base+len(out)+6))
    return out,labels
def split3(b, rep, off, n):
    f=SPLIT_F[n]
    co=off(C_3F); assert bytes(b[co:co+12])==bytes(12); b[co:co+12]=f32(3*f)+f32(1/3)+f32(2/3)
    # layout: copia del layout verticale (indice 2) con tachimetro per colonne larghe 213 (=640/3) e barra piena
    lay=bytearray(b[off(0x597550):off(0x597550)+0xa8])
    assert struct.unpack_from('<i',lay,0)[0]==250
    struct.pack_into('<i',lay,0,250-107); struct.pack_into('<i',lay,0x70,SPLIT_BAR_END)
    for o_ in (0x98,0xa0): struct.pack_into('<i',lay,o_,213-18-42)       # freccia copilota in alto a destra (42 = dimensione con >2 giocatori)
    rep(LAYOUT3,bytes(0xa8),bytes(lay))
    JE,JNE,JA,JBE,JL=0x84,0x85,0x87,0x86,0x8c
    items=[
      ('L','INIT'),('call',0x477820),H('53565755'),                           # push ebx,esi,edi,ebp
        ('call',SCRW),H('33d2b903000000f7f18bf8'),                           # edi = W/3
        ('call',SCRH),H('8be833db'),                                         # ebp = H, ebx = 0
      ('L','ILOOP'),('call',VP_CREATE),b'\x89\x04\x9d'+d32(VP3),             # VP3[k] = nuovo viewport
        H('8bf783fb02'),('j8',0x75,'IW'),('call',SCRW),H('2bc72bc78bf0'),     # w = W3 (ultima colonna: W-2*W3)
      ('L','IW'),H('8bcf0fafcb8bd3c1e204'),                                  # ecx = k*W3, edx = k*16
        b'\x89\x8a'+d32(RECT3),b'\xc7\x82'+d32(RECT3+4)+d32(0),b'\x89\xb2'+d32(RECT3+8),b'\x89\xaa'+d32(RECT3+12),
        H('55566a0051'),b'\xff\x34\x9d'+d32(VP3),('call',VP_SET),            # VP_SET(vp,x,0,w,H)
        ('call',SCRW),H('5055db442404da3424'),b'\xd8\x0d'+d32(C_F),H('d95c240483c404'),   # [esp] = argY = f*W/H
        b'\xff\x35'+d32(C_3F),b'\xff\x34\x9d'+d32(VP3),('call',VP_SETARGS), # argX = 3f
        H('4383fb03'),('jcc',JL,'ILOOP'),H('5d5f5e5bc3'),
      ('L','SEL'),H('3c038a44240c'),('j8',0x75,'SELO'),H('3c02'),('j8',0x77,'SELO'),
        H('0fb6c8'),b'\x8b\x0c\x8d'+d32(VP3),H('5f8bc15ec20400'),
      ('L','SELO'),H('84c0'),('jmp',0x4780d6),
      ('L','RSEL'),H('80f9038a44240c'),('j8',0x75,'RSELO'),H('3c02'),('j8',0x77,'RSELO'),
        H('0fb6c0c1e004'),b'\x05'+d32(RECT3),H('5f5ec20400'),
      ('L','RSELO'),H('84c0'),('jmp',0x4781c0),
      ('L','LAY'),('call',NPL),H('83f803'),('j8',0x75,'LAYO'),b'\xc7\x05'+d32(0x7e800c)+d32(LAYOUT3),
      ('L','LAYO'),('jmp',0x486b30),
      ('L','SPL'),('call',NPL),H('83f803'),('j8',0x74,'SPLT'),H('83f802'),('jcc',JBE,0x48bbc6),('jmp',0x48bb72),
      ('L','SPLT'),H('69c5d500000083c0362bfb03f8894424'+'18897c2428'),('jmp',0x48bbc6),   # x = 54 + giocatore*213
      ('L','BARS'),('call',NPL),H('83f803'),('j8',0x74,'BAR3'),H('83f802'),('jcc',JA,0x4744ba),('jmp',0x4744b2),
      ('L','BAR3')]
    items+=[H('be')+d32(C_T1),('L','BLOOP'),                                    # esi -> 1/3, 2/3 (esi/edi liberi: ripristinati dall'epilogo)
            ('call',SCRW),H('89442450db442450d80ed9050c6e5900d80d30a65600'),
            H('d9c1d8e1d95c2438dec1d95c243cc744244000000000'),
            ('call',SCRH),H('89442450db442450d95c2444'),H('6a018d54242c52'),('call',0x50f860),
            H('83c604'),H('81fe')+d32(C_T2+4),('j8',0x75,'BLOOP')]
    items+=[('jmp',0x4745e6)]
    code,L=asm(CAVE3,items)
    assert CAVE3+len(code)<=0x56a000, hex(CAVE3+len(code))
    rep(CAVE3,bytes(len(code)),code)
    rel=lambda frm,to: struct.pack('<i',to-(frm+5))
    rep(0x478398,H('e883f4ffff'),b'\xe8'+rel(0x478398,L['INIT']))
    rep(0x4780d0,H('8a44240c84c0'),b'\xe9'+rel(0x4780d0,L['SEL'])+b'\x90')
    rep(0x4781ba,H('8a44240c84c0'),b'\xe9'+rel(0x4781ba,L['RSEL'])+b'\x90')
    rep(0x48b164,H('e8c7b9ffff'),b'\xe8'+rel(0x48b164,L['LAY']))
    # mappa del percorso spenta con 3 giocatori (cave nei NOP morti dopo il salto a 0x477932)
    mcode,ML=asm(0x477937,[('L','MAP'),('call',NPL),H('83f803'),('j8',0x74,'MAPZ'),H('a1d4e6a500c3'),('L','MAPZ'),H('33c0c3')])
    rep(0x477937,H('90')*len(mcode),mcode)
    rep(0x504478,H('a1d4e6a500'),H('e8')+rel(0x504478,ML['MAP']))
    rep(0x48bb68,H('e8e333f9ff83f8027654'),b'\xe9'+rel(0x48bb68,L['SPL'])+b'\x90'*5)
    rep(0x4744a8,H('e8a3aafaff83f8027708'),b'\xe9'+rel(0x4744a8,L['BARS'])+b'\x90'*5)
    # valori "da quadranti" solo con 4 giocatori: spostamento a sx di G2/G4, altezze e spaziature HUD
    rep(0x48846f,H('83f802'),H('83f803')); rep(0x4886f0,H('83f803'),H('83f804')); rep(0x48893f,H('83f803'),H('83f804'))
    # orologio di partenza (0x485d60): x centrata nella propria colonna. 1 giocatore x piena (256),
    # 3 giocatori 42 (colonne da 213), 2 e 4 giocatori x/2-34 (colonne/quadranti da 320)
    clk=b'\xe8'+struct.pack('<i',NPL-(0x485e1e+5))+H('8bc88b0683f9017615'+'83f9037507'+'b82a000000eb09'+'d1e883e822'+'90909090')
    rep(0x485e1e,H('e82d91f9ff83f802771285ff740ae81f91f9ff83f80274048b06eb078b06d1e883e822'),clk)
    global CAVE3_END; CAVE3_END=CAVE3+len(code)

# ---- correzioni: pool viewport, riquadro posizione all'arrivo, classe casuale in partita rapida ----
FIX=0x569d64                  # padding libero di .text prima di CAVE
BLK=0xd53040                  # stato "arrivo" per giocatore: 4 x 5 dword (bss .grass)
FIN_G=(0xa414a0,0xa414a4,0xa414d4,0xa414ec,0xa414f0)   # globali condivisi dello stato arrivo (tempo, fase, dissolvenza)
def fixes(b, rep, off):
    assert RECT3+48<=BLK and BLK+80<=SEC_VA+SEC_SIZE
    items=[
      # chiusura viewport (0x477780): libera anche i 3 viewport delle colonne, prima restavano allocati
      # a ogni prova e il pool da 40 si esauriva dopo ~8 prove (crash in VP_CREATE 0x535791 a fine rally)
      ('L','SHUT'),H('56be')+d32(VP3),
      ('L','SL'),H('8b0685c0'),('j8',0x74,'SS'),H('50'),('call',0x534fd0),H('832600'),
      ('L','SS'),H('83c604'),H('81fe')+d32(VP3+12),('j8',0x72,'SL'),H('5ec3'),
      # scambio globali <-> BLK[eax]
      ('L','SWAP'),H('568d3480'),H('8d34b5')+d32(BLK)]
    for g in FIN_G: items+=[H('ad8705')+d32(g)+H('8946fc')]
    items+=[H('5ec3'),
      # wrapper delle callback dello stato "arrivo" (aggiornamento 0x4d5ee0, disegno 0x4d43a0; arg2 = giocatore)
      ('L','WUPD'),H('68')+d32(0x4d5ee0),('j8',0xeb,'W'),
      ('L','WDRW'),H('68')+d32(0x4d43a0),
      ('L','W'),H('0fb644240c50'),('call','SWAP'),H('ff742410ff742410ff54240c870424'),('call','SWAP'),H('5859c20800')]
    code,L=asm(FIX,items)
    assert FIX+len(code)<=CAVE, hex(FIX+len(code))
    rep(FIX,bytes(len(code)),code)
    rel=lambda frm,to: struct.pack('<i',to-(frm+5))
    rep(0x477818,H('c3cccccccc'),b'\xe9'+rel(0x477818,L['SHUT']))
    rep(0x5ad770,d32(0x4d5ee0)+d32(0x4d43a0),d32(L['WUPD'])+d32(L['WDRW']))
    # riquadro posizione: centro 320 con 1 giocatore, 160 in colonne/quadranti da 320, 107 nelle colonne da 213
    rep(0x4d43dc,H('b80200000083f801740c83fe017607bea0000000eb15b8020000003bc61bf681e660ffffff81c640010000'),
        H('8bc6be4001000083f801760fbea000000083f8037505be6b000000')+H('90')*16)
    # partita rapida: classe casuale 0-3 (4WD, 2WD, Gruppo B, Bonus) invece della classe 0, stessa per tutti i giocatori;
    # l'auto di ogni giocatore resta casuale dentro la classe (0x41f870). Cave nei NOP morti dopo la mappa (0x47794a)
    ccode,CL=asm(0x47794a,[('L','CLS'),H('595657516a00'),('call',0x53e620),H('83e0038bd8c3')])
    rep(0x47794a,H('90')*len(ccode),ccode)
    rep(0x41f87d,H('8b5c240c5657'),b'\xe8'+rel(0x41f87d,CL['CLS'])+H('90'))
    return L

for n in NAMES:
    b=bytearray(open(f'{CLEAN}/{n}','rb').read()); pe=pefile.PE(data=bytes(b))
    off=lambda va: pe.get_offset_from_rva(va-BASE)
    def rep(va, old, new):
        o=off(va); ob=bytes.fromhex(old) if isinstance(old,str) else old
        assert bytes(b[o:o+len(ob)])==ob, (n,hex(va),b[o:o+len(ob)].hex(),ob.hex()); assert len(new)==len(ob),(hex(va),len(new),len(ob)); b[o:o+len(ob)]=new
    def repd(va, ln, old, new):
        o=off(va); ins=bytes(b[o:o+ln]); k=ins.find(d32(old)); assert k>0,(n,hex(va),ins.hex()); b[o+k:o+k+4]=d32(new)
    # --- header: nuova sezione + .rdata vsize
    lf=struct.unpack_from('<I',b,0x3c)[0]
    assert struct.unpack_from('<H',b,lf+6)[0]==9 and struct.unpack_from('<I',b,lf+24+56)[0]==SEC_RVA
    sh=0x2e0; assert b[sh:sh+40]==bytes(40)
    b[sh:sh+40]=b'.grass\0\0'+struct.pack('<IIIIIIHHI',SEC_SIZE,SEC_RVA,0,0,0,0,0,0,0xC0000080)
    struct.pack_into('<H',b,lf+6,10); struct.pack_into('<I',b,lf+24+56,SEC_RVA+SEC_SIZE)
    rd=[s for s in pe.sections if s.Name.startswith(b'.rdata')][0]; rdh=rd.get_file_offset()
    assert struct.unpack_from('<I',b,rdh+8)[0]==0x132b2 and rd.SizeOfRawData==0x14000
    struct.pack_into('<I',b,rdh+8,0x14000)
    co=off(CONST); assert bytes(b[co:co+20])==bytes(20), 'slack .rdata non vuoto'
    b[co:co+20]=f32(GRASS_R)+f32(K_OBJ)+f32(M_MID)+f32(SPLIT_F[n])+f32(2*SPLIT_F[n])
    # --- erba: raggio
    for va in (0x4b3cf5,0x4b3d9f,0x4b3dc9,0x4b3dea): rep(va+1,'00007042',f32(GRASS_R))
    for va in (0x4b3f5b,0x4b3f6c,0x4b3f82): rep(va,'d9050caf5600',b'\xd9\x05'+d32(C_R))
    # --- erba: strutture per zona + lista lontana + tetti
    for va,old,new in ((0x4b3d2f,0x818548,ZONES+0x20),(0x4b3d39,0x818538,ZONES+0x10),(0x4b3d43,0x818568,ZONES+0x40),(0x4b3d49,0x818528,ZONES),(0x4b3d4f,0x818558,ZONES+0x30)): repd(va,6,old,new)
    for va,ln,old,new in ((0x4b401b,6,0x81736c,FAR+4),(0x4b4021,6,0x817370,FAR+8),(0x4b4028,6,0x817368,FAR),(0x4b4153,8,0x81736c,FAR+4),(0x4b41fc,7,0x817368,FAR),(0x4b424e,7,0x817368,FAR)): repd(va,ln,old,new)
    repd(0x4b3d70,8,0xaa,N_TOTAL); repd(0x4b4009,6,0x96,N_FAR)
    # --- erba: array ex-stack
    for va,old,new in [
     (0x4b40c9,'8dbc2438060000', b'\xbf'+d32(FLAG1)+b'\x90\x90'),(0x4b40e0,'8dbc24e8060000', b'\xbf'+d32(FLAG2)+b'\x90\x90'),
     (0x4b4102,'898c9c90030000', b'\x89\x0c\x9d'+d32(PTR)),(0x4b4109,'899c9ce8000000', b'\x89\x1c\x9d'+d32(IDX)),
     (0x4b412b,'8dbc1c38060000', b'\x8d\xbb'+d32(FLAG1)+b'\x90'),(0x4b4145,'8dbc1ce8060000', b'\x8d\xbb'+d32(FLAG2)+b'\x90'),
     (0x4b4172,'89949ce8000000', b'\x89\x14\x9d'+d32(IDX)),(0x4b4179,'89b49c90030000', b'\x89\x34\x9d'+d32(PTR)),
     (0x4b41b0,'8a843c38060000', b'\x8a\x87'+d32(FLAG1)+b'\x90'),(0x4b41bf,'8bb4bc90030000', b'\x8b\x34\xbd'+d32(PTR)),
     (0x4b41db,'8a843ce8060000', b'\x8a\x87'+d32(FLAG2)+b'\x90'),(0x4b41e4,'8b84bce8000000', b'\x8b\x04\xbd'+d32(IDX)),
     (0x4b41eb,'c6843c3806000001', b'\xc6\x87'+d32(FLAG1)+b'\x01\x90'),(0x4b4224,'3b8cb490030000', b'\x3b\x0c\xb5'+d32(PTR)),
     (0x4b422d,'8a8434e8060000', b'\x8a\x86'+d32(FLAG2)+b'\x90'),(0x4b4236,'8b84b4e8000000', b'\x8b\x04\xb5'+d32(IDX)),
     (0x4b423d,'c684343806000001', b'\xc6\x86'+d32(FLAG1)+b'\x01\x90')]: rep(va,old,new)
    # --- oggetti: distanza * K (coda di 0x4799f0)
    old='8d0c2451c744241000000000d95c2404d94634d8642418d95c2408d94638d864241cd95c240cff15045eae0083c4048be55dc3'
    new=bytes.fromhex('8d0c2451d95c2404d94634d8642418d95c2408d94638d864241cd95c240cff15045eae00')+b'\xd8\x0d'+d32(C_K)+bytes.fromhex('8be55dc3')
    rep(0x479a10,old,new+b'\x90'*(len(bytes.fromhex(old))-len(new)))
    # --- dettaglio intermedio: soglia alto->basso dettaglio * M sempre
    rep(0x47a1f4,'751f',b'\x90\x90')
    rep(0x47a20b,'d80d30a65600',b'\xd8\x0d'+d32(C_M))
    # --- lista istanze
    rep(0x47a2ca,'8914c5704a7d00', b'\x89\x14\xc5'+d32(INST)); rep(0x47a2d1,'8934c5744a7d00', b'\x89\x34\xc5'+d32(INST+4))
    rep(0x47aba8,'bb704a7d00', b'\xbb'+d32(INST)); rep(0x47a2c0,'3df4010000', b'\x3d'+d32(N_INST))
    # --- split 2 giocatori verticale (codice Xbox 16:9 gia' presente)
    rep(0x478049,'bf01000000',bytes.fromhex('bf00000000'))                              # viewport: sx/dx invece di sopra/sotto
    rep(0x478159,'be01000000',bytes.fromhex('be00000000'))                              # rettangolo HUD: sx/dx
    for va in SPLIT_TV_SITES: rep(va, b'\xe8'+struct.pack('<i',0x406560-(va+5)), bytes.fromhex('b802000000'))
    rep(0x597550+0x70, d32(586), d32(SPLIT_BAR_END))
    rel=lambda frm,to: struct.pack('<i',to-(frm+5))
    cave=(bytes.fromhex('57d90424')+b'\xd8\x0d'+d32(C_F)+bytes.fromhex('d91c245f')+b'\x8b\x1d'+d32(C_2F))
    for vp in (0x7aff4c,0x7aff50):
        cave+=bytes.fromhex('5753')+b'\xff\x35'+d32(vp); cave+=b'\xe8'+rel(CAVE+len(cave),0x535010)
    cave+=b'\xe9'+rel(CAVE+len(cave),0x47795c)
    rep(CAVE,bytes(len(cave)),cave)
    rep(0x477932,'d94424108b0d4cff7a00dcc057d95c24148b5c24145351e8c2d60b008b1550ff7a00575352e8b4d60b00',
        b'\xe9'+rel(0x477932,CAVE)+b'\x90'*37)
    # freccia del copilota in alto a destra nel layout verticale a 2 giocatori (colonna 320, freccia 70, margine 18 come il tachimetro)
    for o_,old_,new_ in ((0x98,128,232),(0x9c,60,75),(0xa0,54,232),(0xa4,385,75)): rep(0x597550+o_,d32(old_),d32(new_))
    split3(b, rep, off, n)
    FL=fixes(b, rep, off)
    # sblocco di tutte le auto, prove e nazioni (funzioni di controllo: ritorno immediato "sbloccato")
    rep(0x50e3b0,bytes.fromhex('6a01e8e9b8ffff85'),bytes.fromhex('b801000000c20400'))   # auto
    rep(0x50e3f0,bytes.fromhex('e8eb0af1ff85c075'),bytes.fromhex('b801000000c20800'))   # prova (nazione, prova)
    rep(0x50e670,bytes.fromhex('5333dbe86808f1ff'),bytes.fromhex('b801000000c20400'))   # nazione
    open(f'{OUT}/{n}','wb').write(b)
    p2=pefile.PE(f'{OUT}/{n}')
    print(f'{n}: sezioni={len(p2.sections)} .grass vsize={hex(p2.sections[-1].Misc_VirtualSize)} rdata vsize={hex(p2.sections[1].Misc_VirtualSize)} md5={hashlib.md5(b).hexdigest()}')
shutil.copyfile(f'{OUT}/cmr4_fov_1610.exe','F:/CMR4/cmr4.exe')
b=open('F:/CMR4/cmr4.exe','rb').read(); pe=pefile.PE('F:/CMR4/cmr4.exe'); off=lambda va: pe.get_offset_from_rva(va-BASE)
print('costanti:', struct.unpack_from('<5f',b,off(CONST)))
print('fine barra layout 2:', struct.unpack_from('<i',b,off(0x597550+0x70))[0])
for va,ln in [(0x4b3cf5,5),(0x4b3f5b,6),(0x4b3d70,8),(0x4b4009,6),(0x479a34,6),(0x47a1f1,5),(0x47a20b,6),(0x47a2c0,5),(0x47aba8,5),(0x4b41bf,7),(0x478049,5),(0x478159,5)]+[(v,5) for v in SPLIT_TV_SITES]+[(0x477932,6),(CAVE,51)]:
    for i in md.disasm(b[off(va):off(va)+ln], va): print(f'  {i.address:x}: {i.mnemonic} {i.op_str}')
print('cave split3 fino a', hex(CAVE3_END), ' layout3 x tachimetro:', struct.unpack_from('<i',b,off(LAYOUT3))[0], ' costanti 3f/t1/t2:', struct.unpack_from('<3f',b,off(C_3F)))
for i in md.disasm(b[off(CAVE3):off(CAVE3_END)], CAVE3): print(f'  {i.address:x}: {i.bytes.hex():<22} {i.mnemonic} {i.op_str}')
print('correzioni:', {k:hex(v) for k,v in FL.items()})
for i in md.disasm(b[off(FIX):off(CAVE)], FIX):
    if i.address>FL['W']+40: break
    print(f'  {i.address:x}: {i.bytes.hex():<22} {i.mnemonic} {i.op_str}')
print('  tabella stato arrivo:', [hex(x) for x in struct.unpack_from('<2I',b,off(0x5ad770))])
for va,ln in ((0x477818,5),(0x4d43dc,27),(0x41f87d,6),(0x47794a,17)):
    for i in md.disasm(b[off(va):off(va)+ln], va): print(f'  {i.address:x}: {i.mnemonic} {i.op_str}')
for va,ln in ((0x485e1e,35),(0x478398,5),(0x4780d0,6),(0x4781ba,6),(0x48b164,5),(0x504478,5),(0x48bb68,5),(0x4744a8,5),(0x48846f,3),(0x4886f0,3),(0x48893f,3)):
    for i in md.disasm(b[off(va):off(va)+ln], va): print(f'  {i.address:x}: {i.mnemonic} {i.op_str}')
