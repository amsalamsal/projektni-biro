# Saobraćajni znakovi iz SketchUp modela

Kako je napravljen `shared/catalog/traffic-signs.json` i modeli `Assets/Traffic/road.traffic_sign/znakovi/*.skp`
iz korisnikovih fajlova `Desktop/znakovi/Znakovi_01..07.skp`:

1. `1_izvoz_iz_sketchupa.rb` – staviti u SketchUp Plugins i pokrenuti SketchUp: svaki objekat iz fajlova zapiše kao
   trouglove s bojama (`izvoz/Znakovi_0N.json`), pa se obriše.
2. `2_prepoznavanje.py <izlaz.json>` – po `signs_map.py` (koji objekat je koji znak, grupa, naziv) računa podnožje
   stupa svakog znaka i pravi spisak poslova (`znakovi_posao.json` = id, fajl, indeks, podnožje).
3. `3_modeli_i_lica.rb` – ponovo u SketchUpu: svaki znak kao zaseban .skp s tačkom umetanja u dnu stupa i lice
   znaka kao površine s bojama (`izvoz/znakovi/lica.json`).
4. `4_katalog.py signs.json lica.json shared/catalog/traffic-signs.json` – pogled sprijeda (mm, x od osi stupa,
   y od tla, slojevi od zadnjeg prema prednjem), zatim `python3 tools/traffic_signs.py` usklađuje izbor znaka u
   katalogu.
