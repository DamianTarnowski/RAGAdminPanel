namespace FragmentLab;

internal static class Samples
{
    internal static string Text(bool english) => english ? English : Polish;

    private const string Polish = """
        O świcie ścieżka kończy się kilka kroków wcześniej niż wczoraj. Rzeka przez noc weszła na łąkę. Z wody wystają tylko białe czubki słupków, które wyznaczały zakręt.

        Pierwszy odzywa się zimorodek. Krótki gwizd dociera do nas znad olchy, a chwilę później nad taflą przemyka błękitna smuga. Ptak znika za trzcinami i wraca z małą rybą.

        Rozstawiamy lunetę na suchym skrawku brzegu. Na drugim planie widać stado czajek. Liczymy je po kilka razy, bo co chwilę któraś znika za kępą turzycy.

        Przy pomoście woda jest już spokojna. Na wilgotnej desce leży pióro nakrapiane jasnymi plamkami. Zostawiamy je na miejscu i robimy szkic w notesie.

        Po południu wracamy tą samą drogą. Na piasku obok naszych śladów biegnie drugi, znacznie węższy trop. Dochodzi do pierwszego słupka i urywa się tuż przy wodzie.

        Wieczorem zestawiamy oba szkice. Dopiero teraz zauważamy, że olcha na pierwszym rysunku ma dwie dolne gałęzie. Na drugim jedna z nich jest już pod wodą.
        """;

    private const string English = """
        At dawn the path ends a few steps earlier than it did yesterday. The river has spread across the meadow overnight. Only the pale tips of the marker posts show where the path used to bend.

        A kingfisher makes the first sound. A short whistle comes from the alder. A moment later a streak of blue skims the water. The bird slips behind the reeds and returns with a small fish.

        We set up the telescope on a dry patch of bank. A flock of lapwings moves in the distance. We count them several times as one bird after another disappears behind a clump of sedge.

        The water is still by the pier. On a damp plank lies a feather flecked with tiny pale spots. We leave it where it is and make a sketch in the notebook.

        In the afternoon we take the same path back. A much narrower trail crosses the sand beside our footprints. It leads to the first marker post and stops at the water.

        That evening we compare the two sketches. Only then do we notice that the alder in the first drawing has two low branches. In the second drawing one of them is underwater.
        """;
}
