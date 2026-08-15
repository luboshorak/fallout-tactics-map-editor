# Skynet Tactics Editor — uživatelská příručka

Vytvořil **Skynet** · [fallout.czech-games.net](https://fallout.czech-games.net/)

## 1. K čemu editor slouží

Skynet Tactics Editor otevírá mise Fallout Tactics ve formátu `.mis`, rozbaluje jejich data světa a zobrazuje dlaždice i entity pomocí grafiky z nainstalované hry. Cílem je ovládání podobné stavitelské hře: viditelné díly lze vybírat z katalogu, přetahovat do scény, přímo posouvat a upravovat bez práce s binárními záznamy.

Editor je stále ve vývoji. Pracujte s kopiemi misí a každou změnu ověřte ve hře.

## 2. Otevření mise

Klikněte na **Open map** a vyberte soubor `.mis`. Výchozí umístění kampaně z GOG bývá:

```text
Fallout Tactics\core\campaigns\missions\core
```

Editor od umístění mise směrem vzhůru vyhledá složku `core`. Dlaždice a sprity se načítají na pozadí a průběh ukazuje stavový řádek. Názvy a popisy postav či předmětů se berou z lokalizace nainstalované hry. Herní obsah proto může zůstat česky, i když ovládací prvky editoru jsou anglicky.

## 3. Kamera a výběr

- Tažením levého nebo pravého tlačítka posouváte mapu.
- Po najetí myší se přesně ten prvek, který lze vybrat, žlutě orámuje.
- Podržte **Ctrl** a klikněte levým nebo pravým tlačítkem. Další Ctrl+kliknutí přidávají nebo odebírají prvky z hromadného výběru.
- Podržte **Ctrl** a táhněte levým nebo pravým tlačítkem. Prvek se vybere a přesune se celá vybraná skupina.
- Podržte **Shift** a táhněte levým tlačítkem. Obdélník vybere všechny prvky v dané oblasti. **Ctrl+Shift** přidá oblast k dosavadnímu výběru.
- Je-li vybraný právě jeden prvek, lze jej otáčet kolečkem nad ním, pomocí **Ctrl+kolečko**, klávesami **Q/E** nebo tlačítky rotace v Position nudge. Hromadný výběr se záměrně neotáčí. Mimo výběr kolečko přibližuje a oddaluje směrem k ukazateli.
- **Ctrl+C** zkopíruje celý výběr. U jediného prvku **Ctrl+V** zahájí umístění kopie na zvolené místo. U skupiny **Ctrl+V** vytvoří a označí kopii posunutou o jeden krok mřížky se zachováním všech vzájemných rozestupů; další vložení pokračuje od nejnovější kopie.
- Klávesou **Delete** smažete všechny vybrané prvky jako jednu vratnou operaci.
- **Ctrl+Z** vrací změnu a **Ctrl+Y** ji zopakuje.
- **Esc** ukončí pokládání z katalogu nebo zruší výběr.
- **Fit map** zobrazí celou viditelnou scénu.
- Dvě tlačítka otáčení přepínají čtyři izometrické pohledy.

Otočení pohledu slouží jen pro editaci. Mapa se znovu izometricky promítne a vybere grafiku odpovídající směru, ale souřadnice mise se neotáčejí ani nepřepisují.

## 4. Patra a vrstvy

Posuvník **Visible height** skryje geometrii a entity nad zvolenou světovou výškou. Budovy tak lze otevírat patro po patře. Zaškrtávátka samostatně řídí postavy a vozidla, interaktivní objekty a předměty, technické pomocné entity a překryv **Entry and exit fields**. Vstup se bere ze skutečného `SinglePlayerSpawn`, výstupní kosočtverce z nativního příznaku výstupních dlaždic v misi.

Je-li zapnuto **Entry and exit fields**, Ctrl+kliknutí na tyrkysovou značku vstupu vybere skutečný spawn, který lze Ctrl+tažením přesunout. Ctrl+kliknutí na zelenou buňku výstupu vybere celou propojenou výstupní plochu. Ctrl+tažením ji přesuňte na odpovídající podlahu nebo použijte Position nudge pro posun o jedno pole. Přenášejí se pouze nativní příznaky výstupu; grafika podlah zůstává na místě. Delete odstraní příznaky vybrané plochy bez smazání podlah a Ctrl+Z operaci vrátí.

Tlačítko **Restore game view** kdykoliv obnoví doporučenou výšku celé mapy, zapne postavy, vozidla a interaktivní herní objekty a skryje technické pomocné body.

Podlaha pod entitou se kreslí před ní. Vyšší podlaha ji může zakrýt jako strop pouze tehdy, když podle světových souřadnic skutečně leží nad ní; vzdálená podlaha v jiné části mapy už postavu neschová. Postavy a vozidla se díky tomu nezapadají do silnic a současně zůstává zachováno správné vícepatrové překrývání.

## 5. Stavební katalog

Levý katalog obsahuje prototypy dlaždic a bezpečně kopírovatelné entity, které už mise obsahuje. Hledejte podle názvu nebo zvolte kategorii. Položku uchopte, přetáhněte do mapy a pusťte na cílovém místě. Konstrukční díly se přichytávají k mřížce odpovídající svému typu a výšku přebírají ze skutečné podlahy pod ukazatelem. Nad prázdným místem se použije nejbližší podlaha, nikoliv horní mez Visible height. Přidání zachová přiblížení i polohu kamery.

Každý konstrukční prototyp zachovává skutečný počátek mřížky použitý jeho existujícími instancemi v misi. Tažení používá násobky velikosti mřížky místo zaokrouhlení vůči globální nule, takže odtažený díl lze vrátit přesně na původní pole. Tlačítka Position nudge posunují konstrukční výběr o jedno celé pole.

Některé dlaždice mají směrové varianty NW, NE, SE a SW. Otočení drženého dílu vybere odpovídající prototyp, pokud v misi existuje. Jinak se díl nezmění a vysvětlení se objeví ve stavovém řádku.

Editor inventáře postavy prohledává kompletní nainstalovanou knihovnu definic v `core/entities` i `core/entities_0/entities`. Umí bezpečně importovat také předmět, který dosud v otevřené misi vůbec nebyl, včetně obrázku, lokalizovaného názvu a popisu, třídních dat a upravitelné ceny `ValueBase`.

## 6. Postavy a vozidla

Po výběru pomocí Ctrl se vpravo zobrazí:

- lokalizované jméno a popis;
- úroveň, rasa či typ, životy, akční body a postoj, pokud jsou přítomné;
- předměty v rukou a zbroj;
- obsah batohu;
- povaha AI, řečové klíče, skriptový tag a zdrojová definice.

U vozidla se navíc zobrazují jeho skutečné odkazy na řidiče, střelce, cestující a kapacita. Postava navázaná na některé sedadlo je zastoupena vozidlem a v mapě se podruhé nekreslí. Pouhá blízkost nestačí: postava bez datové vazby zůstává samostatná.

Jméno se překládá pomocí lokalizačních dat Fallout Tactics. Řetězce jako `CORE_rec_hm09` jsou technické klíče, nikoliv jména postav.

### Editor inventáře

Tlačítko **Add item** otevře katalog předmětů s obrázkem, lokalizovaným popisem, kategorií a cenou v **zátkách**. Předmět lze vyhledat, filtrovat, změnit jeho cenu a přidat do batohu. Editor kopíruje skutečný graf inventární entity z mise, nevytváří neúplnou náhražku.

Vybranému předmětu v inventáři lze změnit cenu `ValueBase` nebo jej odebrat. Všechny tyto operace podporují návrat a opakování změny.

### Editor definic `.ent`

Pokud vybraná postava odkazuje na definici dostupnou v rozbalených herních datech, použijte **Edit .ent definition…** v kartě Behavior, speech & scripts. Okno čte skutečný samostatný soubor entity a zpřístupní bezpečně popsané textové, celočíselné, desetinné a logické ESH vlastnosti. Vnořené atributy a dovednosti jsou zobrazené cestami, například `Attributes / Stats / strength`.

Tlačítko **Save definition as…** vytvoří samostatnou kopii `.ent`. Původní herní definici z tohoto dialogu nelze přepsat. Neznámé bloky zůstanou bajt po bajtu zachované, velikosti vnořených ESH bloků se znovu sestaví a výsledek se před oznámením úspěchu znovu načte. Samostatná definice je součást modu; její uložení potají nepřepisuje všechny existující instance postav v misi.

## 7. Dveře, brány a terminály

U vhodných entit se zobrazí karta **Lock & terminal**.

- Dveře s vlastnostmi `Is Lockable`, `Is Locked` a `Chance to Unlock` umožňují jejich nastavení. Herní dovedností je **Lockpick**.
- Terminál třídy `ScienceSwitch` nabízí `Science Difficulty`. Herní dovedností je **Science**.
- Obyčejný terminál typu `Switch` může být řízen výhradně skriptem a žádnou vlastní obtížnost nemít.
- Některé brány a zvláštní dveře nemají vlastnosti zámku vůbec. Editor tuto skutečnost vypíše a nebude do záznamu vkládat odhadnuté bajty.

Tlačítko **Apply interaction settings** zapíše podporované hodnoty přímo do původních ESH vlastností entity. Uložení a opětovné otevření jejich zachování ověřuje.

## 8. Uložení a testování

Použijte **Save a copy**. Editor vytvoří kompletní `.mis`, zkomprimuje jej a nový soubor okamžitě znovu načte. Pokud kontrola selže, zobrazí chybu. Neznámé a nepodporované části se podle možností zachovávají.

Doporučený postup:

1. původní misi nechte nedotčenou;
2. ukládejte pod novým názvem;
3. misi připojte způsobem vyžadovaným vaším modem Fallout Tactics;
4. ve hře vyzkoušejte průchodnost, triggery, dveře, inventáře a skripty;
5. vraťte se do editoru a pokračujte po menších změnách.

Strukturální kontrola nemůže zaručit správné chování mise. Triggery a skripty mohou záviset na přesných tazích, odkazech, regionech a souřadnicích.

## 9. Řešení problémů

**Chybí grafika:** otevřete misi z běžné struktury `core` Fallout Tactics a ověřte přítomnost `tiles_0`/`tiles_0.bos` a archivů se sprity.

**Objekt nelze otočit:** mise nemusí obsahovat další směrovou variantu dané dlaždice.

**Brána nemá nastavení zámku:** její původní definice nemá nativní vlastnosti zámku a může ji řídit skript.

**Herní obsah není anglicky:** názvy a popisy pocházejí z lokalizace hry; samotné ovládání editoru zůstává anglické.

**Uložená mise jde otevřít v editoru, ale ne ve hře:** vraťte originál a vyzkoušejte menší změnu. Prověřte skripty, tagy a registraci mise v kampani.

## 10. Autor a licence

Skynet Tactics Editor vytvořil **Skynet** pro [fallout.czech-games.net](https://fallout.czech-games.net/). Zdrojový kód lze kopírovat a upravovat podle vlastní permisivní licence projektu za podmínky, že zůstane viditelně uveden autor a odkaz na web.

Fallout a Fallout Tactics jsou ochranné známky příslušných vlastníků. Herní data nejsou součástí editoru ani jeho licence.
