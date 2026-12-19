; Name prefixes shared by all CMR04 countries -> kind of slot. Included by the country maps,
; after their own rules and after they have defined the presets used here:
;   @road @ground @rock @wall   surfaces (blend with a pool of DR2 materials)
;   @tree @treeline @bush       plants (canopy with DR2 foliage)
; A cut-out among them that is thin stalks becomes the map's `cutout` recipe; other cut-outs
; under a surface rule are objects and are only enlarged.
; Whatever no rule names (buildings, signs, vehicles, people, barriers, banners) is enlarged.

; ---- start and finish areas (per stage): their objects (boxes, tables, cones, result boards)
; are only enlarged; of the surfaces, ground first, the rest is road
SL_[A-Z]_*  upscale scale=2
FL_[A-Z]_*  upscale scale=2
SL_*_G1     @ground
FL_*_G1     @ground
SL_*        @road
FL_*        @road

; ---- plants
; fern fronds are drawn leaflet by leaflet: enlarged, not redrawn with other leaves
BSH_FRN*    upscale scale=2
BSH_LT1*    upscale scale=2
TRS_*       @treeline
TS_*        @treeline
TSH_*       @treeline
TSWD*       @treeline
TRE_*       @tree stalks=0
BSH_*       @bush
HDG_*       @bush
FRS_*       @bush
GEN_FOL*    @bush
3DG_*       @bush
3D_*        @bush
LN_*        @bush

; ---- roads
T_*         @road
RD_*        @road
RD1_*       @road
TC_*        @road
TMN_*       @road
TLW_*       @road
TDN_*       @road
TDS2*       @road
TM_*        @road
TJ2T*       @road
QRD_*       @road
JNC_*       @road
SR_*        @road
SRJ_*       @road
SR22*       @road
SR12*       @road
SRB_*       @road
LRJ_*       @road
RUT_*       @road
SR1X*       @road
SR2X*       @road
SR52*       @road
S12S*       @road
T2T1*       @road
T2TC*       @road
T2B2*       @road

; ---- rock faces, banks, boulders
B_RK*       @rock
BR_RK*      @rock
BK12*       @rock
RB2B*       @rock
RB2W*       @rock
BK_*        @rock
BNK_*       @rock
RK_*        @rock
RKRD*       @rock
RKGR*       @rock
RKTP*       @rock
RKTR*       @rock
RCT_*       @rock
RCK_*       @rock
ROC_*       @rock
ROK_*       @rock
BOU_*       @rock
VAL_*       @rock
CLF_*       @rock
GREY*       @rock
RB_*        @rock
RB2D*       @rock
QRY_*       @rock
QPIT*       @rock
MQJ_*       @rock
CL_*        @rock

; ---- dry-stone walls
WAL_*       @wall
WL_*        @wall
PL_*        @wall
TUR_*       @wall

; ---- ground: grass, earth, gravel, snow and their transitions
G_*         @ground
G1_*        @ground
G2_*        @ground
G6_*        @ground
GR_*        @ground
GR1_*       @ground
GR2_*       @ground
GR3_*       @ground
GR6_*       @ground
GR12*       @ground
GR42*       @ground
GR2U*       @ground
GR2G*       @ground
GR2L*       @ground
GRK2*       @ground
GRD2*       @ground
GRD3*       @ground
GRLB*       @ground
GRRK*       @ground
GRA_*       @ground
G12G*       @ground
G12M*       @ground
G2ML*       @ground
G2DG*       @ground
G2EM*       @ground
GC_*        @ground
GC1_*       @ground
GF_*        @ground
GFB2*       @ground
GM_*        @ground
GM1_*       @ground
GM12*       @ground
GM42*       @ground
GM4A*       @ground
GMB2*       @ground
GMGC*       @ground
GP2B*       @ground
GP2E*       @ground
GP2G*       @ground
GP42*       @ground
GB2E*       @ground
GTWM*       @ground
MD_*        @ground
MDT_*       @ground
MDA_*       @ground
ML_*        @ground
ML1A*       @ground
ML2A*       @ground
ML2G*       @ground
ML2M*       @ground
ML2S*       @ground
MLBR*       @ground
MT_*        @ground
MG_*        @ground
MGC_*       @ground
MUD_*       @ground
HF_*        @ground
HF1_*       @ground
HF2_*       @ground
HFB_*       @ground
H12H2*      @ground
H12H3*      @ground
H12H4*      @ground
H12ML1*     @ground
RH_*        @ground
RV_*        @ground
SF_*        @ground
SFB_*       @ground
S_*         @ground
SNOB*       @ground
SC_*        @ground
SC2R*       @ground
SCH_*       @ground
UN_*        @ground
UN1_*       @ground
UN2_*       @ground
UB_*        @ground
UB2G*       @ground
UB2M*       @ground
UB2B*       @ground
DE_*        @ground
DE2B*       @ground
DE2D*       @ground
DG2M*       @ground
DRT_*       @ground
DCH_*       @ground
DH_*        @ground
D_*         @ground
CC_*        @ground
CR_*        @ground
CRM_*       @ground
C12M*       @ground
C2_*        @ground
C2A2*       @ground
EA_*        @ground
EA2G*       @ground
EAC2*       @ground
FF_*        @ground
FLD_*       @ground
JM_*        @ground
JG_*        @ground
LG2M*       @ground
PG2M*       @ground
PIC_*       @ground
PM_*        @ground
PTH_*       @ground
QG3_*       @ground
YG_*        @ground
ML2F*       @ground
M42M*       @ground
GMGF*       @ground
GR1D*       @ground
GR1X        @ground
GR2X        @ground
GRBEX       @ground
GH2A*       @ground
BE2B*       @ground
G2T1*       @ground
G2TC*       @ground
TL2G        @ground
CJ_*        @ground
GF1_*       @ground

; ---- everything else: only enlarged, and twice is all an enlargement gives
*           upscale scale=2
