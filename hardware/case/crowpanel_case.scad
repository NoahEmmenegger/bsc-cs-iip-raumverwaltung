// =====================================================================
// CrowPanel Advanced 7" (ESP32-P4) – Gehäuse mit NFC-Fach (Elechouse PN532 V3)
// OpenSCAD (getestet mit 2021.01). Alle Masse in mm.
//
// Koordinaten = CrowPanel-STEP:
//   X = lange Kante (+X = Seite OHNE USB-C -> NFC-Fach)
//   Z = kurze Kante (oben = +Z)
//   Y = Dicke (+Y = Front/Glas, -Y = Rückseite)
//
// Teil wählen (im Customizer oder per CLI: openscad -D 'part="back"' -o x.stl ...):
//   "assembly"  Vorschau aller Teile
//   "front"     Frontrahmen          (druckfertig, Front unten)
//   "back"      Rückschale           (druckfertig, Rückseite unten)
//   "switch"    Schalter-Schlitten (Gabel nach unten drucken)
//   "stand"     Stütze (2x drucken), Winkel über stand_angle
//   "wall"      Wandhalter VESA 75
// =====================================================================

part = "assembly"; // [assembly, front, back, switch, stand, wall]
stand_angle = 15;  // [5:1:35] Neigung nach hinten
// Befestigung VESA: "nut" = M4-Sechskantmutter seitlich einschieben, "insert" = M4-Einpressmutter
vesa_fastener = "nut"; // [nut, insert]
explode = 0;       // [0:5:60] Explosionsabstand in der Vorschau

$fn = 48;
eps = 0.01;

// ---------------------------------------------------------------- Parameter
WALL      = 2.4;
Y_FRONT   = 3.6;    // Front aussen
LIP_IN    = 2.1;    // Innenseite Display-Lippe (Glas bei 2.0)
SKIN_IN   = 2.4;    // Innenseite NFC-Haut (1.2 mm)
PCB_FRONT = -4.0;
PCB_BACK  = -5.7;
Y_SPLIT   = PCB_BACK;
Y_BACK    = -24.0;
BACK_IN   = Y_BACK + WALL;

IN_X0 = -89.7; IN_X1 = 136.3;
IN_Z0 = -52.5; IN_Z1 = 52.5;
R_OUT = 6.0;
R_IN  = R_OUT - WALL;
OUT_X0 = IN_X0 - WALL; OUT_X1 = IN_X1 + WALL;
OUT_Z0 = IN_Z0 - WALL; OUT_Z1 = IN_Z1 + WALL;

GLASS_X = 82.45; GLASS_Z0 = -50.0;
POCKET_CLR = 0.3;
WIN_X = 80.25; WIN_Z = 47.8; WIN_CH = 1.0;

HOLES      = [[-85.5,-49],[-85.5,49],[85.5,-49],[85.5,49]];   // PCB-Bohrungen M3
NFC_SCREWS = [[130,47],[130,-47]];
PILOT_R    = 1.25;     // Ø2.5 Kernloch M3 (selbstschneidend)
SCREW_HEAD_Y = -14.0;  // Kopfauflage M3x16

NFC_X0 = 92.0; NFC_SIZE = 43.3; NFC_ZC = 8.0;
NFC_X1 = NFC_X0 + NFC_SIZE;
NFC_Z0 = NFC_ZC - NFC_SIZE/2; NFC_Z1 = NFC_ZC + NFC_SIZE/2;
NFC_PCB_T = 1.6;

VESA_XC = 12.5; VESA_ZC = 0; VESA = 75;
VESA_PTS = [for (sx=[-1,1]) for (sz=[-1,1]) [VESA_XC+sx*VESA/2, VESA_ZC+sz*VESA/2]];
INSERT_R = 2.8;          // Ø5.6 für M4-Einpressmutter
NUT_AF   = 7.0 + 0.35;   // M4-Mutter SW7 + Spiel
NUT_H    = 3.2 + 0.3;    // M4-Mutter 3.2 + Spiel
VESA_BOSS_END = -15.0;

BTN_Z = [34.75, 20.25]; BTN_X = 84.2;
// Ein/Aus-Schalter: Schlitten in Schwalbenschwanz-Führung auf der Rückwand-Innenseite
SW_XC = -83.67;          // Hebelmitte X
SW_LEVER_Z = -26.44;     // Hebelmitte Z (Stellung laut STEP)
SL_W  = 10.0;            // Schlittenbreite an der Wand (Schwalbenschwanz)
SL_T  = 2.0;             // Schlittendicke (45°-Flanken)
SL_L  = 14.0;            // Schlittenlänge in Schieberichtung
SL_CLR = 0.25;           // Spiel in der Führung
RAIL_Z0 = -36.0; RAIL_Z1 = -18.0;   // Führungsschiene (oben offen zum Einschieben)
KNOB = 4.0;              // Griff 4 x 4 mm
SL_TRAVEL = 3.0;         // Reserve je Richtung (Hebel begrenzt den Weg selbst)
LEDS = [[-86.05,0],[-81.25,0]];
MICS = [[86.13,-40.12],[-86.13,-40.12]];
// PN532-Modul laut STEP (PN532_NFC_Assembly): 42.7 x 40.4 x 2.0, Bauteilseite nach vorne,
// höchstes Bauteil DIP-Schalter 4.5 mm, 2 Befestigungslöcher Ø3.0 diagonal.
// Modul-Koordinaten (x,z) -> Gehäuse: X = NFC_XC - z, Z = NFC_ZC + x  (I2C-Stiftleiste zeigt nach unten)
NFC_XC = (NFC_X0+NFC_X1)/2;
NFC_SW_H = 4.5;
NFC_PCB_FY = SKIN_IN - NFC_SW_H - 0.5;       // Vorderseite Modul-PCB (Bauteilseite)
NFC_MHOLES = [[-13.95,-12.6],[13.85,12.6]];   // Befestigungslöcher
NFC_MSUPP  = [[-17.0,17.0],[17.0,-17.0]];     // Auflagestifte in den anderen Ecken
function nfc2case(m) = [NFC_XC - m[1], NFC_ZC + m[0]];

// ---------------------------------------------------------------- Helfer
module box(x0,x1,y0,y1,z0,z1) translate([x0,y0,z0]) cube([x1-x0,y1-y0,z1-z0]);
module cylY(x,z,r,y0,y1,fn=0) translate([x,y0,z]) rotate([-90,0,0]) cylinder(r=r,h=y1-y0,$fn=(fn>0?fn:$fn));
module cylX(x0,x1,y,z,r) translate([x0,y,z]) rotate([0,90,0]) cylinder(r=r,h=x1-x0);
// Quader mit gerundeten Kanten parallel zu Y
module rbox(x0,x1,y0,y1,z0,z1,r) {
    rr = max(min(r,(x1-x0)/2-eps,(z1-z0)/2-eps),0.05);
    hull() for (x=[x0+rr,x1-rr]) for (z=[z0+rr,z1-rr]) cylY(x,z,rr,y0,y1);
}
// Ring entlang der Innenkontur (Offsets positiv = nach innen)
module ring(y0,y1,o_out,o_in) difference() {
    rbox(IN_X0+o_out,IN_X1-o_out,y0,y1,IN_Z0+o_out,IN_Z1-o_out,max(R_IN-o_out,0.3));
    rbox(IN_X0+o_in,IN_X1-o_in,y0-1,y1+1,IN_Z0+o_in,IN_Z1-o_in,max(R_IN-o_in,0.3));
}
// Langloch (lang in Z) durch eine Seitenwand in X
module stadiumX(x0,x1,yc,zc,lz,ly) hull() for (s=[-1,1]) cylX(x0,x1,yc,zc+s*(lz-ly)/2,ly/2);

// Ausschnitte über die Trennebene (in Front UND Rückschale)
module side_cutouts() {
    for (zc=[10.45,-10.45]) {                                     // USB-C
        stadiumX(OUT_X0-1, IN_X0+0.5, -6.8, zc, 12.8, 6.8);
        stadiumX(OUT_X0-1, OUT_X0+1.0, -6.8, zc, 16.0, 10.0);     // Senkung -> 1.4 mm Restwand
    }
    // microSD-Schlitz oben (Karte von +Z)
    translate([0,0,IN_Z1-0.5]) linear_extrude(OUT_Z1-IN_Z1+1.5)
        translate([62.1,-9.2]) offset(r=1) offset(delta=-1) square([14,4.8]);
    cylY(69.1, OUT_Z1+7.2, 9, -6.8-15, -6.8+15, 96);              // Griffmulde
}

// ---------------------------------------------------------------- Frontrahmen
module nfc_icon_2d() {
    a = 48; w = 1.7;
    for (R=[4,8,12]) intersection() {
        translate([-7.5,0]) difference() { circle(r=R+w/2,$fn=96); circle(r=R-w/2,$fn=96); }
        L = 3*(R+w);
        translate([-7.5,0]) polygon([[0,0],[L*cos(-a),L*sin(-a)],[L,0],[L*cos(a),L*sin(a)]]);
    }
    translate([-7.5,0]) circle(r=1.3);
}
module nfc_frame_2d() {
    S = NFC_SIZE + 3.0;
    difference() {
        offset(r=4) offset(delta=-4) square(S,center=true);
        offset(r=3.2) offset(delta=-3.2) square(S-1.6,center=true);
    }
}
// 2D (u=rechts in Frontansicht, v=oben) -> Gravur in die Front
module engrave(depth) {
    cx = (NFC_X0+NFC_X1)/2;
    multmatrix([[-1,0,0,cx],[0,0,1,Y_FRONT-depth],[0,1,0,NFC_ZC],[0,0,0,1]])
        linear_extrude(depth+0.1) children();
}

module front_frame() {
    difference() {
        union() {
            difference() {
                hull() {                                               // Aussenkörper mit Fase 1.2
                    rbox(OUT_X0,OUT_X1,Y_SPLIT,Y_FRONT-1.2,OUT_Z0,OUT_Z1,R_OUT);
                    rbox(OUT_X0+1.2,OUT_X1-1.2,Y_SPLIT,Y_FRONT,OUT_Z0+1.2,OUT_Z1-1.2,R_OUT-1.2);
                }
                rbox(IN_X0,IN_X1,Y_SPLIT-1,SKIN_IN,IN_Z0,IN_Z1,R_IN);
            }
            box(IN_X0,89.5,-3.6,SKIN_IN,IN_Z0,IN_Z1);                  // massiver Rahmen ums Glas
            for (h=HOLES) cylY(h[0],h[1],2.7,PCB_FRONT,-3.5);          // Auflagen PCB
            ring(Y_SPLIT-2.0,Y_SPLIT,-1.2,0);                          // Feder
            // NFC-Modul: 2 Schraubdorne (M3x6) + 2 Auflagestifte
            for (m=NFC_MHOLES) let(c=nfc2case(m)) cylY(c[0],c[1],2.9,NFC_PCB_FY,SKIN_IN+eps,32);
            for (m=NFC_MSUPP)  let(c=nfc2case(m)) cylY(c[0],c[1],1.5,NFC_PCB_FY,SKIN_IN+eps,24);
            for (s=NFC_SCREWS) cylY(s[0],s[1],3.5,Y_SPLIT,SKIN_IN+eps);   // Schraubdorne NFC-Fach
        }
        // Glastasche (oben bis zur Wand für die Flexkabel)
        box(-GLASS_X-POCKET_CLR,GLASS_X+POCKET_CLR,-4.5,LIP_IN,GLASS_Z0-POCKET_CLR,IN_Z1+eps);
        box(-87.2,-80.0,-4.5,-1.5,25.4,38.9);                          // THT-Pins CN2
        for (h=HOLES) cylY(h[0],h[1],PILOT_R,PCB_FRONT-0.1,Y_FRONT-1.0,24);
        for (s=NFC_SCREWS) cylY(s[0],s[1],PILOT_R,Y_SPLIT-0.1,Y_FRONT-0.8,24);
        for (m=NFC_MHOLES) let(c=nfc2case(m)) cylY(c[0],c[1],PILOT_R,NFC_PCB_FY-0.1,Y_FRONT-1.0,24);
        // Displayfenster mit 45°-Fase
        box(-WIN_X,WIN_X,LIP_IN-0.5,Y_FRONT+1,-WIN_Z,WIN_Z);
        hull() {
            box(-WIN_X,WIN_X,Y_FRONT-WIN_CH,Y_FRONT-WIN_CH+eps,-WIN_Z,WIN_Z);
            box(-WIN_X-WIN_CH-1,WIN_X+WIN_CH+1,Y_FRONT+1,Y_FRONT+1+eps,-WIN_Z-WIN_CH-1,WIN_Z+WIN_CH+1);
        }
        engrave(0.6) nfc_icon_2d();
        engrave(0.4) nfc_frame_2d();
        side_cutouts();
    }
}

// ---------------------------------------------------------------- Rückschale
module vesa_boss_add(p) {
    if (vesa_fastener=="nut") cylY(p[0],p[1],6.5,BACK_IN-0.1,VESA_BOSS_END);
    else                      cylY(p[0],p[1],5.0,BACK_IN-0.1,-15.5);
}
module vesa_boss_cut(p) {
    if (vesa_fastener=="nut") {
        cylY(p[0],p[1],2.25,Y_BACK-1,VESA_BOSS_END-0.6,24);           // M4 Durchgang
        dir = p[1] > VESA_ZC ? -1 : 1;                                // Einschub Richtung Gehäusemitte
        translate([p[0],BACK_IN,p[1]]) rotate([-90,0,0]) rotate([0,0,30])
            cylinder(r=NUT_AF/sqrt(3),h=NUT_H,$fn=6);                 // Sechskanttasche
        box(p[0]-NUT_AF/2,p[0]+NUT_AF/2,BACK_IN,BACK_IN+NUT_H,
            min(p[1],p[1]+dir*12),max(p[1],p[1]+dir*12));             // Einschubkanal
    } else cylY(p[0],p[1],INSERT_R,Y_BACK-1,-16.5,32);
}

module back_shell() {
    hx0=68.4; hx1=89.4; wz=8.0; slit=0.8;
    difference() {
        union() {
            difference() {
                hull() {
                    rbox(OUT_X0,OUT_X1,Y_BACK+1.2,Y_SPLIT,OUT_Z0,OUT_Z1,R_OUT);
                    rbox(OUT_X0+1.2,OUT_X1-1.2,Y_BACK,Y_SPLIT,OUT_Z0+1.2,OUT_Z1-1.2,R_OUT-1.2);
                }
                rbox(IN_X0,IN_X1,BACK_IN,Y_SPLIT+1,IN_Z0,IN_Z1,R_IN);
            }
            for (h=HOLES)      { cylY(h[0],h[1],4.5,BACK_IN-0.1,SCREW_HEAD_Y); cylY(h[0],h[1],3.25,SCREW_HEAD_Y-eps,Y_SPLIT); }
            for (h=NFC_SCREWS) { cylY(h[0],h[1],4.5,BACK_IN-0.1,SCREW_HEAD_Y); cylY(h[0],h[1],3.5, SCREW_HEAD_Y-eps,Y_SPLIT); }
            for (p=VESA_PTS) vesa_boss_add(p);
            slider_rails();                                                            // Führung Schalter-Schlitten
            for (l=LEDS) cylY(l[0],l[1],1.8,Y_BACK+0.5,-6.8,24);                       // Lichtleiter
            for (m=MICS) cylY(m[0],m[1],2.5,Y_BACK+0.5,-7.4,32);                       // Schallkanäle
        }
        for (h=concat(HOLES,NFC_SCREWS)) {
            cylY(h[0],h[1],1.7,Y_BACK-1,Y_SPLIT+1,24);
            cylY(h[0],h[1],3.1,Y_BACK-1,SCREW_HEAD_Y,32);
        }
        for (p=VESA_PTS) vesa_boss_cut(p);
        // Schlitz für den Griff (oben bis zum Schienenende, damit der Schlitten eingeschoben werden kann)
        box(SW_XC-KNOB/2-0.4,SW_XC+KNOB/2+0.4,Y_BACK-1,BACK_IN+0.1,SW_LEVER_Z-KNOB/2-SL_TRAVEL,RAIL_Z1+eps);
        for (l=LEDS) cylY(l[0],l[1],1.0,Y_BACK-1,-6.7,16);
        for (m=MICS) cylY(m[0],m[1],1.25,Y_BACK-1,-7.3,16);
        // Flex-Taster BOOT/RESET (Zunge 1.2 mm, Gelenk bei X=68.4)
        for (zc=BTN_Z) {
            z0=zc-wz/2; z1=zc+wz/2;
            box(hx0,hx1,Y_BACK+1.2,BACK_IN+0.2,z0,z1);
            box(hx0,hx1+slit,Y_BACK-1,BACK_IN+0.3,z1,z1+slit);
            box(hx0,hx1+slit,Y_BACK-1,BACK_IN+0.3,z0-slit,z0);
            box(hx1,hx1+slit,Y_BACK-1,BACK_IN+0.3,z0-slit,z1+slit);
            cylY(BTN_X,zc,2.2,Y_BACK-1,Y_BACK+0.4,32);
        }
        // Lüftungsschlitze
        for (zc=[47.5,-47.5]) for (i=[0:19]) let(x=-70+i*7)
            rbox(x-1.2,x+1.2,Y_BACK-1,BACK_IN+0.5,zc-2.6,zc+2.6,1.15);
        ring(Y_SPLIT-2.2,Y_SPLIT+0.5,-1.35,0.6);                               // Nut
        side_cutouts();
    }
    for (zc=BTN_Z) cylY(BTN_X,zc,1.6,Y_BACK+1.15,-10.6,24);                     // Stössel (nach dem Ausdünnen)
}

// ---------------------------------------------------------------- Schalter-Schlitten
// Querschnitt (X,Y) des Schwalbenschwanzes, breit an der Wand
module dovetail_2d(c=0) polygon([
    [SW_XC-SL_W/2-c, BACK_IN-1], [SW_XC+SL_W/2+c, BACK_IN-1],
    [SW_XC+SL_W/2+c, BACK_IN],   [SW_XC+SL_W/2-SL_T+c, BACK_IN+SL_T+c],
    [SW_XC-SL_W/2+SL_T-c, BACK_IN+SL_T+c], [SW_XC-SL_W/2-c, BACK_IN]]);

module slider_rails() difference() {
    box(max(SW_XC-SL_W/2-3.5, IN_X0-1.0), SW_XC+SL_W/2+3.0, BACK_IN-eps, BACK_IN+SL_T, RAIL_Z0, RAIL_Z1);
    translate([0,0,RAIL_Z0-1]) linear_extrude(RAIL_Z1-RAIL_Z0+2) dovetail_2d(SL_CLR);
}

module switch_ext() {   // = Schalter-Schlitten
    sx=SW_XC; sz=SW_LEVER_Z; yp=BACK_IN+SL_T; yt=yp+4.5; ye=-9.8;
    difference() {
        union() {
            translate([0,0,sz-SL_L/2]) linear_extrude(SL_L) intersection() {      // Platte
                dovetail_2d(0); translate([sx-20,BACK_IN]) square([40,SL_T]);
            }
            hull() {                                                              // 45°-Übergang
                box(sx-SL_W/2+SL_T,sx+SL_W/2-SL_T,yp-eps,yp,sz-SL_L/2,sz+SL_L/2);
                box(sx-2,sx+2,yt,yt+eps,sz-2.5,sz+2.5);
            }
            box(sx-2,sx+2,yt,ye,sz-2.5,sz+2.5);                                   // Säule
            box(sx-KNOB/2,sx+KNOB/2,Y_BACK-1.0,BACK_IN+eps,sz-KNOB/2,sz+KNOB/2);  // Griff
        }
        // Gabel für den Hebel (1.5 x 1.5), quer offen, mit Einführschräge
        box(sx-3,sx+3,-11.25,ye+0.1,sz-0.95,sz+0.95);
        hull() {
            box(sx-3,sx+3,ye-0.5,ye-0.5+eps,sz-0.95,sz+0.95);
            box(sx-3,sx+3,ye+0.1,ye+0.1+eps,sz-1.55,sz+1.55);
        }
        for (dz=[-1.2,0,1.2]) box(sx-KNOB/2-0.1,sx+KNOB/2+0.1,Y_BACK-1.1,Y_BACK-0.6,sz+dz-0.3,sz+dz+0.3);
    }
}

// ---------------------------------------------------------------- Stütze
function v2add(a,b) = [a[0]+b[0],a[1]+b[1]];
function v2mul(a,s) = [a[0]*s,a[1]*s];
function stand_pts(th) = let(
    u=[sin(th),cos(th)], t=[-cos(th),sin(th)],
    B=[Y_BACK,OUT_Z0], hb=6, tp=6,
    Lf=(Y_FRONT-Y_BACK)*cos(th)+10, Lb=78,
    P1=v2add(B,v2mul(t,-Lf)), P2=v2add(P1,v2mul(u,-hb)),
    P4=v2add(B,v2mul(t,Lb)),  P3=v2add(P4,v2mul(u,-hb)),
    ztop=VESA_ZC+VESA/2+10)
    [[Y_BACK,ztop],B,P1,P2,P3,P4,[Y_BACK-tp,12],[Y_BACK-tp,ztop]];

// waagrechtes Loch in Y-Richtung mit 45°-Dach Richtung +X (= oben beim Druck auf der Seite)
module teardropY(x,z,r,y0,y1) hull() {
    cylY(x,z,r,y0,y1,32);
    box(x+r*sqrt(2)-0.01,x+r*sqrt(2),y0,y1,z-0.01,z+0.01);
}

module stand(th=stand_angle, width=16, xc=VESA_PTS[0][0]) {
    pts = stand_pts(th);
    zl = VESA_ZC-VESA/2;                     // untere Schraube
    zu = VESA_ZC+VESA/2;                     // obere Schraube
    access_r = 4.25;                         // Ø8.5: Kopf M4 (Ø7) + Werkzeug geht durch
    difference() {
        multmatrix([[0,0,1,xc-width/2],[1,0,0,0],[0,1,0,0],[0,0,0,1]])   // 2D (Y,Z) -> extrudiert in X
            linear_extrude(width) offset(r=1) offset(delta=-1) difference() {
                polygon(pts);
                offset(delta=-6) polygon(pts);
            }
        for (z=[zl,zu]) teardropY(xc,z,2.25,Y_BACK-7,Y_BACK+1);      // M4 Durchgang
        teardropY(xc,zl,access_r,-300,Y_BACK-6);                      // Werkzeug-/Kopfdurchgang ganz durch
        teardropY(xc,zu,access_r,-300,Y_BACK-6);                      // oben (dort ohnehin frei)
    }
}

// ---------------------------------------------------------------- Wandhalter
module wall_mount() {
    T=6;
    difference() {
        hull() {
            rbox(VESA_XC-47,VESA_XC+47,Y_BACK-T+1,Y_BACK,VESA_ZC-47,VESA_ZC+47,6);
            rbox(VESA_XC-46,VESA_XC+46,Y_BACK-T,Y_BACK,VESA_ZC-46,VESA_ZC+46,5);
        }
        for (p=VESA_PTS) {                                               // Senkkopf M4 von der Wandseite
            cylY(p[0],p[1],2.25,Y_BACK-T-1,Y_BACK+1,24);
            translate([p[0],Y_BACK-T-eps,p[1]]) rotate([-90,0,0]) cylinder(r1=4.6,r2=2.6,h=2.0);
        }
        for (x=[VESA_XC-25,VESA_XC+25]) {                                // Schlüssellöcher
            zb=VESA_ZC+8; zt=VESA_ZC+20;
            cylY(x,zb,4.5,Y_BACK-T-1,Y_BACK+1);
            hull() { cylY(x,zb,2.25,Y_BACK-T-1,Y_BACK+1); cylY(x,zt,2.25,Y_BACK-T-1,Y_BACK+1); }
            hull() { cylY(x,zb,4.5,Y_BACK-3.5,Y_BACK+1); cylY(x,zt,4.5,Y_BACK-3.5,Y_BACK+1); }
        }
        rbox(VESA_XC-14,VESA_XC+14,Y_BACK-T-1,Y_BACK+1,VESA_ZC-30,VESA_ZC-6,4);
    }
}

// ---------------------------------------------------------------- Ausgabe
module print_front() rotate([-90,0,0]) translate([-(OUT_X0+OUT_X1)/2,-Y_FRONT,0]) front_frame();     // Front -> Bett
module print_back()  rotate([90,0,0])  translate([-(OUT_X0+OUT_X1)/2,-Y_BACK,0])  back_shell();      // Rückseite -> Bett
module print_switch() rotate([-90,0,0]) translate([-SW_XC,9.8,-SW_LEVER_Z]) switch_ext();
module print_stand() rotate([0,-90,0]) translate([-VESA_PTS[0][0]+8,0,0]) stand();
module print_wall()  rotate([90,0,0]) translate([-VESA_XC,-(Y_BACK-6),-VESA_ZC]) wall_mount();

if (part=="front")  print_front();
if (part=="back")   print_back();
if (part=="switch") print_switch();
if (part=="stand")  print_stand();
if (part=="wall")   print_wall();
// Teile in Panel-Koordinaten (zum Abgleich mit dem CrowPanel-STEP)
if (part=="front_raw") front_frame();
if (part=="back_raw")  back_shell();
if (part=="switch_raw") switch_ext();
if (part=="assembly") {
    color("lightgray")  translate([0, explode,0]) front_frame();
    color("steelblue")  back_shell();
    color("crimson")    translate([0,-explode*1.5,0]) switch_ext();
    color("darkorange") for (p=[VESA_PTS[0],VESA_PTS[2]]) translate([0,-explode*2,0]) stand(stand_angle,16,p[0]);
}
