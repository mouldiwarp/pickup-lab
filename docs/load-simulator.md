# Load Simulator

![Load Simulator](images/loadsim.png)

The Load Simulator shows how pickups would sound in a guitar circuit. Instead of using the measured curves, which may have been captured under different loads, it rebuilds each pickup from its measured **DC resistance (R), inductance (L) and self capacitance (C)** and puts every pickup through the same circuit. That makes the comparison fair.

Pickups come from the Compare page. If Compare is empty, the first three in the library are used. Add more with **Add pickup**.

Curves are labelled **modelled**. They are an electrical model, not a measurement, and don't include eddy-current losses in covers, baseplates or magnets. Use them to compare pickups and circuits, not to predict an exact curve.

## The model

```
             R        L
  pickup ──/\/\/──‿‿‿‿──┬────────┬──────────── volume pot (input lug 3)
                       C│      tone pot             │
                        │        +             top section ‖ treble bleed
                        │      tone cap             │
                       GND       │             wiper (lug 2) ──┬── cable C ── amp input R
                                GND                            │
                                                       bottom section
                                                               │
                                                              GND
```

- **Pickup:** R and L in series, with the self capacitance C across the coil.
- **Tone circuit:** the tone pot resistance in series with the tone cap, across the pickup. The resistance follows the **Tone** knob.
- **Volume pot:** modelled as a proper **divider**. The **Volume** knob sets where the wiper sits. The top section (input lug to wiper) is in series with the signal, and the bottom section (wiper to ground) is in parallel with the output.
- **Output:** cable capacitance and the amp's input resistance, after the volume pot.

The response is calculated from 20 Hz to 20 kHz and plotted up to 10 kHz (nothing above that matters for a guitar pickup) in dB, with 0 dB being the pickup's flat low-frequency output.

### Knob law

Both knobs use an **audio (log) taper**. The fraction of the pot at a knob setting *k* (0–10) is

```
(10^(k/10) − 1) / 9
```

So most of the resistance change happens in the bottom part of the knob's travel, as on a real audio-taper pot. Volume 5 leaves about 24% of the pot between the wiper and ground.

### Tone near 0

Close to tone 0 the tone cap sits almost directly across the pickup and resonates with its inductance. You will see a **new, lower and broader bump** in the low mids (about 450–500 Hz for a typical 4.5 H humbucker with a 0.022 µF cap). This is real: it's the well-known "woman tone" effect, and real guitars do it too. The app shows a short note when the Tone knob is below 2.

## Guitar circuit values

| Setting | Default | Notes |
| --- | --- | --- |
| Cable | 470 pF | About 3–5 m of typical guitar cable. Low-capacitance cable is 200–300 pF. |
| Volume pot | 500 kΩ | 250 kΩ is typical for single coils. 0 = no pot. |
| Tone pot | 500 kΩ | |
| Tone cap | 0.022 µF | In microfarads (µF), as builders usually write it: 0.022 µF is 22 nF. 0.047 µF is common in single-coil guitars. **Common** lists the usual values from 0.01 to 0.22 µF; you can type anything up to 0.47 µF. 0 = no tone circuit. |
| Amp input | 1000 kΩ | 1 MΩ is standard for valve amps. |

Click into any value to type a number and press Return, or use the up/down buttons (the tone cap has the **Common** menu instead). Values outside the allowed range are pulled back to the nearest limit. **Reset to defaults from Settings** restores the values from **Settings → Load model**.

## Treble bleed

A treble bleed is a small network soldered between the volume pot's **input lug and wiper**. As you turn the volume down, the top section of the pot gets larger and starts to cut treble together with the cable capacitance. The bleed gives the treble a path around the pot.

It does nothing with the volume on 10, so turn the volume down to see it. It also needs a volume pot in the circuit.

When a bleed is on, the chart shows:

- solid curves **with** the bleed, and dashed curves **without** it for comparison
- the RC corner frequency of the bleed network
- a column showing how much each pickup gains at 3 kHz compared with no bleed

### 1. Capacitor only

```
  lug 3 ──┤├── lug 2
```

The simplest bleed. It lets treble through freely, so the sound gets **brighter and thinner** as you turn down, because the bass is still cut by the pot.

| Preset | Value |
| --- | --- |
| 1960s Fender Telecaster | 1000 pF (1 nF) |
| | 680 pF |
| Common starting point | 470 pF |
| Subtle | 220 pF |

### 2. Capacitor and resistor in series (Kinman style)

```
  lug 3 ──┤├──/\/\/── lug 2
```

The series resistor limits how much treble can bypass the pot, so the effect is **more restrained** and the volume sweep stays more even.

| Preset | Capacitor | Series resistor |
| --- | --- | --- |
| Kinman | 1.2 nF | 130 kΩ |
| | 1 nF | 100 kΩ |
| | 1.2 nF | 120 kΩ |

### 3. Series resistor, with a resistor across the capacitor (Fender American Professional style)

```
           ┌──┤├──┐
  lug 3 ───┤      ├──/\/\/── lug 2
           └/\/\/─┘
```

The resistor across the cap lets some **full-range** signal through as well as treble, so the guitar keeps more overall level and some bass when turned down.

| Preset | Capacitor | Resistor across cap | Series resistor |
| --- | --- | --- | --- |
| Fender American Professional | 1.2 nF | 130 kΩ | 20 kΩ |
| Alternative value | 1.2 nF | 150 kΩ | 20 kΩ |

### What to expect

For a typical humbucker with the volume on 5, comparing the level at 3 kHz with 200 Hz:

- **No bleed:** the resonant peak disappears (from about +6 dB to below 0 dB).
- **Capacitor only:** restores the most treble.
- **Series:** the most restrained.
- **Hybrid:** keeps the most overall level, bass included.

All the values are starting points. Most builders adjust them by ear.

### Sources

- [Premier Guitar: Deep-diving into treble bleed networks](https://www.premierguitar.com/diy/mod-garage/mod-garage-deep-diving-into-treble-bleed-networks)
- [Seymour Duncan: 3 popular treble bleed mods](https://www.seymourduncan.com/blog/latest-updates/3-popular-treble-bleed-mods-what-you-need-to-know)
- [Fender: How a treble bleed circuit can affect your tone](https://www.fender.com/articles/tech-talk/how-a-treble-bleed-circuit-can-affect-your-tone)
- [Stratocaster Design: Treble bleed](https://stratocasterdesign.com/index.php/treble-bleed)

## Chart

- **Y axis** stays fixed while you change values, so you can see the effect of each change. Choose −24 to +24, −48 to +24 or −72 to +24 dB. Curves quieter than the range run along the bottom.
- **Peak labels** show each pickup's resonant frequency and level, with a dot and a dashed line in the pickup's colour. Labels stack when peaks are close together, and only appear when there is a real resonant bump.
- The table below the chart lists the modelled peak frequency and level for each pickup.
