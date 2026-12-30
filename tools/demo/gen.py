import math, os, sys, random
out = sys.argv[1]; os.makedirs(out, exist_ok=True)
random.seed(7)
# name, class, magnet, L(H), R(ohm), Cpf, gauss, date, time, dna or None, turns, awg, insul, polarity
P = [
 ("NECK_PAF_A2","HUMBUCKER","ALNICO 2",4.15,7650,175,310,"2026-11-18","10:12:40",None,"5000 + 5000","42 AWG","PLAIN ENAMEL","NORTH"),
 ("BRIDGE_PAF_A5","HUMBUCKER","ALNICO 5",4.95,8550,190,560,"2026-11-18","10:31:02",(52,61,44,58,55),"5300 + 5300","42 AWG","PLAIN ENAMEL","NORTH"),
 ("HOT_BRIDGE_A5","HUMBUCKER 50 MM","ALNICO 5",8.35,16400,125,600,"2026-11-20","14:05:51",(31,47,55,46,78),"7800 + 7800","44 AWG","PLAIN ENAMEL","NORTH"),
 ("CERAMIC_HB_BRIDGE","HUMBUCKER","CERAMIC 8",7.05,13600,140,820,"2026-11-21","09:48:12",(38,52,68,63,70),"","43 AWG","POLY","SOUTH"),
 ("MINI_HB_NECK","MINI HUMBUCKER","ALNICO 5",2.95,7050,110,480,"2026-11-22","16:20:30",None,"","43 AWG","POLY","NORTH"),
 ("P90_NECK","P90","ALNICO 5",6.55,7900,150,420,"2026-11-24","11:02:44",(58,50,42,55,66),"9800","42 AWG","PLAIN ENAMEL","NORTH"),
 ("P90_BRIDGE","P90","ALNICO 5",7.45,8750,155,430,"2026-11-24","11:20:09",None,"10500","42 AWG","PLAIN ENAMEL","NORTH"),
 ("TELE_BRIDGE_A5","TELE BRIDGE","ALNICO 5",2.95,7150,95,980,"2026-11-26","15:41:27",(71,66,35,74,40),"8400","42 AWG","FORMVAR","SOUTH"),
 ("STRAT_NECK_A5","SINGLE COIL","ALNICO 5",2.35,5850,90,1050,"2026-11-27","10:05:18",(66,70,33,68,48),"7600","42 AWG","FORMVAR","NORTH"),
 ("STRAT_MID_A5","SINGLE COIL","ALNICO 5",2.42,5950,92,1040,"2026-11-27","10:16:55",None,"7700","42 AWG","FORMVAR","SOUTH"),
 ("STRAT_BRIDGE_A5","SINGLE COIL","ALNICO 5",2.88,6650,98,1020,"2026-11-27","10:29:40",None,"8500","42 AWG","FORMVAR","NORTH"),
 ("G_NECK_PAF_A2","HUMBUCKER","ALNICO 2",4.18,7690,178,305,"2026-12-01","19:33:06",None,"","42 AWG","PLAIN ENAMEL","NORTH"),
]
if "--batch" in sys.argv:  # a dozen of the same pickup: one out of tolerance, one measured twice (see batch.py)
    P = []
    for i in range(1, 13):
        for name, high in [(f"TELE_{i:03d}", i in (5, 9))] + ([(f"TELE_{i:03d}_R2", False)] if i == 5 else []):
            L = 2.95 * random.uniform(0.975, 1.025); R = 7150 * (1.085 if high else random.uniform(0.98, 1.02))
            t = f"10:{i * 4 + 2 * name.endswith('R2'):02d}:10"
            P.append((name,"TELE BRIDGE","ALNICO 5",round(L,3),round(R),95+i%3,970+i*2,"2026-12-14",t,(71,66,35,74,40),"8400","42 AWG","FORMVAR","SOUTH"))
def curve(L, R, Cpf, Cload_pf=470, Rload=None):
    rows=[]
    C=Cpf*1e-12
    for i in range(400):
        f = i*59.551
        if i==0: rows.append("0.00,nan,nan"); continue
        w=2*math.pi*f
        # coil: series R+jwL, shunt C; unloaded into 1M, loaded into 200k||(C+Cload)
        def gain(Cs, Rl):
            zl = complex(R, w*L)
            ysh = complex(1/Rl, w*Cs)
            return 1/abs(1 + zl*ysh)
        u = 20*math.log10(gain(C, 1e6))
        l = 20*math.log10(gain(C+Cload_pf*1e-12, 2.0e5))
        lu = f"{u:.3f}"; ll = f"{l:.3f}" if f < 21000 else "nan"
        rows.append(f"{f:.2f},{lu},{ll}")
    return rows
def peak(L,R,C,Rl):
    best=(0,-99)
    for i in range(1,400):
        f=i*59.551; w=2*math.pi*f
        g=20*math.log10(1/abs(1+complex(R,w*L)*complex(1/Rl,w*C)))
        if g>best[1]: best=(f,g)
    return best
for (n,cls,mag,L,R,Cpf,gs,d,t,dna,turns,awg,ins,pol) in P:
    C=Cpf*1e-12; Cl=C+470e-12
    srf=1/(2*math.pi*math.sqrt(L*C)); lrf=1/(2*math.pi*math.sqrt(L*Cl))
    fu,pu=peak(L,R,C,1e6); fl,pl=peak(L,R,Cl,2e5)
    qu=10**(pu/20); ql=10**(pl/20)
    meta=[("fileName1",n),("date",d),("hour",t),("comments",""),
      ("RfinalMetadata",R*1.004),("ResistanceAt20C",R),("ParasiticCapacitanceFromScan_pF",Cpf),
      ("InductancefromScan",L),("Temperature",20.5+random.random()*2),("SelfResonantFreq",fu),("SelfResonantPeak_dB",pu),
      ("LoadedResonantFreq",fl),("LoadedResonantPeak_dB",pl),("Q_natural_unloaded",qu),("Q_natural_loaded",ql),
      ("ResonanceFreqForInductance",lrf*0.92),("LoadedPeakLoss_dB",pl-pu),("SeriesQ",2*math.pi*1000*L/R*3),
      ("CalculatedLoadedResonantFreq",lrf),
      ("TestIntegrity","[P1]Q FULL BW | [P1]CONF HIGH | [P2]Q FULL BW | [P2]CONF HIGH | [P1]LC MODEL OK | "),
      ("Brightness",dna[0] if dna else ""),("Clarity",dna[1] if dna else ""),("Compression",dna[2] if dna else ""),
      ("Attack",dna[3] if dna else ""),("Body",dna[4] if dna else ""),("loadGS",gs),("polarity",pol),("magnetType",mag),
      ("magnetShape","BAR" if "HUMBUCKER" in cls or "P90" in cls else "ROD"),("pickup_class",cls),("turns",turns),
      ("wireAWG",awg),("insulation",ins),("wireTension",""),("windingMode","SCATTER"),("fillingFactor",""),
      ("heightCoil",""),("materialCoil","NONE")]
    lines=["# META"]+[f"{k},{(f'{v:.8f}' if isinstance(v,float) else v)}" for k,v in meta]+["# DATA"]+curve(L,R,Cpf)
    open(os.path.join(out,n+".txt"),"w").write("\n".join(lines)+"\n")
print(len(P))
