using MusicPlayer.Controls;
using MusicPlayer.Models;
using MusicPlayer.Pages;
using MusicPlayer.Services;

namespace MusicPlayer.Tests;

/// <summary>La Biblioteca: permiso, secciones, buscador, listas y lo que pasa al tocar cada fila.</summary>
[Collection(PaginasCollection.Name)]
public sealed class LibraryPageTests : PageHost
{
    private void SeedSongs()
    {
        Store.Add(1, "Alfa", "Grupo A", "Disco A", albumId: 10);
        Store.Add(2, "Beta", "Grupo A", "Disco A", albumId: 10);
        Store.Add(3, "Gamma", "Grupo B");
        Store.Add(4, "", "", "");
    }

    private async Task<LibraryPage> OpenAsync()
    {
        var page = new LibraryPage();
        Appear(page);
        await Settle();
        return page;
    }

    [Fact]
    public async Task Al_abrir_explora_y_ensena_los_grupos()
    {
        SeedSongs();

        var page = await OpenAsync();

        Assert.Equal(L("LibraryTitle"), page.Title);
        Assert.Equal(L("SearchPlaceholder"), Named<Entry>(page, "SearchEntry").Placeholder);
        var artists = Rows<ArtistRow>(page, "ArtistsView");
        Assert.Equal(["Grupo A", "Grupo B"], artists.Select(a => a.Name));
        Assert.Equal(Loc.Format("SongCountMany", 2), artists[0].Subtitle);
        Assert.Equal(L("SongCountOne"), artists[1].Subtitle);
        Assert.True(Named<CollectionView>(page, "ArtistsView").IsVisible);
        Assert.False(Named<VisualElement>(page, "StatusPanel").IsVisible);
        Assert.False(DialogOpen(page));
    }

    [Fact]
    public async Task Las_canciones_se_pintan_con_sus_textos_ya_resueltos()
    {
        SeedSongs();
        var page = await OpenAsync();

        Click(page, "SongsTabButton");

        var songs = Rows<SongRow>(page, "SongsView");
        Assert.True(Named<CollectionView>(page, "SongsView").IsVisible);
        Assert.False(Named<CollectionView>(page, "ArtistsView").IsVisible);
        var alfa = songs.Single(s => s.Song.Id == 1);
        Assert.Equal("Grupo A · Disco A", alfa.Subtitle);
        Assert.Equal("3:20", alfa.Duration);
        Assert.Equal("Grupo B", songs.Single(s => s.Song.Id == 3).Subtitle);
        var unknown = songs.Single(s => s.Song.Id == 4);
        Assert.Equal("4", unknown.Title);
        Assert.Equal(L("UnknownArtist"), unknown.Subtitle);
        Assert.Equal(Application.Current!.Resources["SegmentButtonSelected"], Named<ImageButton>(page, "SongsTabButton").Style);
    }

    [Fact]
    public async Task Una_cancion_solo_con_album_lo_lleva_de_subtitulo()
    {
        Store.Add(1, "Suelta", album: "Solo disco");
        var page = await OpenAsync();
        Assert.Equal("Solo disco", Rows<SongRow>(page, "SongsView")[0].Subtitle);
    }

    [Fact]
    public async Task Recupera_la_ultima_cancion_en_pausa_si_no_suena_nada()
    {
        SeedSongs();
        Settings.LastSongId = 3;

        await OpenAsync();

        var (queue, index) = Playback.LastPrepare!.Value;
        Assert.Equal(3, queue[index].Id);
        Assert.DoesNotContain("play", Playback.Calls);
    }

    [Fact]
    public async Task No_recupera_nada_si_ya_suena_algo_o_la_cancion_ya_no_existe()
    {
        SeedSongs();
        Settings.LastSongId = 99;
        await OpenAsync();
        Assert.Null(Playback.LastPrepare);

        Settings.LastSongId = 1;
        Playback.Current = Songs.Make(50, "Otra");
        await OpenAsync();
        Assert.Null(Playback.LastPrepare);
    }

    [Fact]
    public async Task Sin_permiso_lo_pide_y_si_lo_niega_ofrece_los_ajustes_del_sistema()
    {
        SeedSongs();
        Access.Granted = false;
        var page = new LibraryPage();
        Appear(page);

        var text = await AnswerDialog(page, L("Cancel"));

        Assert.Contains(L("PermissionTitle"), text);
        Assert.Equal(0, Access.Requests);
        Assert.True(Named<VisualElement>(page, "StatusPanel").IsVisible);
        Assert.Equal(L("PermissionDeniedTitle"), Named<Label>(page, "StatusTitle").Text);
        var action = Named<Button>(page, "StatusActionButton");
        Assert.True(action.IsVisible);
        Assert.Equal(L("GrantAccess"), action.Text);

        Click(page, "StatusActionButton");
        Assert.Equal(1, Access.SettingsOpened);
        Assert.Empty(Store.Queries);
    }

    [Fact]
    public async Task Con_el_permiso_concedido_en_el_dialogo_explora()
    {
        SeedSongs();
        Access.Granted = false;
        var page = new LibraryPage();
        Appear(page);

        // Pedir el permiso manda la app a segundo plano y al volver se repite OnAppearing: no puede
        // salir un segundo dialogo.
        Appear(page);
        await Settle();
        Assert.Single(((Grid)page.Content).Children.OfType<Grid>(), g => g.StyleId == "__modernDialogOverlay");

        await AnswerDialog(page, L("GrantAccess"));

        Assert.Equal(1, Access.Requests);
        Assert.True(Library.HasScanned);
        Assert.Equal(2, Rows<ArtistRow>(page, "ArtistsView").Count);
    }

    [Fact]
    public async Task Si_el_sistema_niega_el_permiso_tambien_se_explica()
    {
        Access.Granted = false;
        Access.GrantOnRequest = false;
        var page = new LibraryPage();
        Appear(page);

        await AnswerDialog(page, L("GrantAccess"));

        Assert.Equal(L("PermissionDeniedMessage"), Named<Label>(page, "StatusMessage").Text);
    }

    [Fact]
    public async Task Una_biblioteca_vacia_lo_dice_y_ofrece_volver_a_explorar()
    {
        var page = await OpenAsync();

        Assert.Equal(L("EmptyLibraryTitle"), Named<Label>(page, "StatusTitle").Text);
        Assert.Equal(L("RescanLibrary"), Named<Button>(page, "StatusActionButton").Text);

        Store.Add(1, "Nueva", "Grupo");
        Click(page, "StatusActionButton");
        await Settle();

        Assert.Equal(2, Store.Queries.Count);
        Assert.Single(Rows<ArtistRow>(page, "ArtistsView"));
        Assert.False(Named<VisualElement>(page, "StatusPanel").IsVisible);
    }

    [Fact]
    public async Task El_boton_de_explorar_de_la_barra_vuelve_a_leer_el_indice()
    {
        var page = await OpenAsync();
        Invoke(page, "OnRescanClicked", null, EventArgs.Empty);
        await Settle();
        Assert.Equal(2, Store.Queries.Count);
    }

    [Fact]
    public async Task El_buscador_filtra_las_tres_secciones_y_atras_lo_vacia()
    {
        SeedSongs();
        Playlists.Create("Grupo para el coche");
        Playlists.Create("Otra");
        var page = await OpenAsync();
        var search = Named<Entry>(page, "SearchEntry");

        search.Text = "grupo a";

        Assert.Equal(["Grupo A"], Rows<ArtistRow>(page, "ArtistsView").Select(a => a.Name));
        Assert.Equal([1L, 2], Rows<SongRow>(page, "SongsView").Select(s => s.Song.Id).Order());

        search.Text = "coche";
        Assert.Equal(["Grupo para el coche"], Rows<PlaylistRow>(page, "PlaylistsView").Select(p => p.Name));
        Assert.Equal(L("NoResultsTitle"), Named<Label>(page, "StatusTitle").Text);
        Assert.False(Named<Button>(page, "StatusActionButton").IsVisible);

        Assert.True((bool)Invoke(page, "OnBackButtonPressed")!);
        Assert.Equal(string.Empty, search.Text);
        Assert.Equal(2, Rows<ArtistRow>(page, "ArtistsView").Count);
        Assert.False((bool)Invoke(page, "OnBackButtonPressed")!);
    }

    [Fact]
    public async Task Tocar_una_cancion_reproduce_lo_que_se_ve_con_el_filtro_incluido()
    {
        SeedSongs();
        var page = await OpenAsync();
        Named<Entry>(page, "SearchEntry").Text = "grupo a";
        var rows = Rows<SongRow>(page, "SongsView");

        Invoke(page, "OnSongTapped", RowSender(rows[1]), EventArgs.Empty);

        var (queue, index) = Playback.LastPlay!.Value;
        Assert.Equal(rows.Select(r => r.Song.Id), queue.Select(s => s.Id));
        Assert.Equal(rows[1].Song.Id, queue[index].Id);
    }

    [Fact]
    public async Task Un_toque_sin_fila_no_hace_nada()
    {
        var page = await OpenAsync();
        Invoke(page, "OnSongTapped", new Label(), EventArgs.Empty);
        Invoke(page, "OnSongLongPressed", null, EventArgs.Empty);
        Invoke(page, "OnArtistTapped", null, new TappedEventArgs(null));
        Invoke(page, "OnPlaylistTapped", null, new TappedEventArgs(null));
        Invoke(page, "OnSongMenuClicked", null, EventArgs.Empty);
        Invoke(page, "OnPlaylistMenuClicked", null, EventArgs.Empty);
        await Settle();
        Assert.Empty(Playback.Calls);
        Assert.Empty(Navigations);
        Assert.False(DialogOpen(page));
    }

    [Fact]
    public async Task Tocar_un_grupo_o_una_lista_abre_su_ficha()
    {
        SeedSongs();
        var list = Playlists.Create("Viaje")!;
        var page = await OpenAsync();

        Invoke(page, "OnArtistTapped", RowSender(Rows<ArtistRow>(page, "ArtistsView")[1]), new TappedEventArgs(null));
        Click(page, "PlaylistsTabButton");
        var row = Rows<PlaylistRow>(page, "PlaylistsView").Single(p => p.Id == list.Id);
        Invoke(page, "OnPlaylistTapped", RowSender(row), new TappedEventArgs(null));
        await Settle();

        Assert.Equal(nameof(ArtistPage), Navigations[0].Route);
        Assert.Equal("Grupo B", Navigations[0].Parameters![ArtistPage.NameParameter]);
        Assert.Equal(nameof(PlaylistPage), Navigations[1].Route);
        Assert.Equal(list.Id, Navigations[1].Parameters![PlaylistPage.IdParameter]);
    }

    [Fact]
    public async Task La_seccion_de_listas_tiene_su_estado_vacio_y_crea_listas()
    {
        var page = await OpenAsync();
        Click(page, "PlaylistsTabButton");

        Assert.True(Named<VisualElement>(page, "PlaylistsContainer").IsVisible);
        Assert.Equal(L("NoPlaylistsTitle"), Named<Label>(page, "NoPlaylistsTitle").Text);
        Assert.False(Named<VisualElement>(page, "StatusPanel").IsVisible);

        Click(page, "NewPlaylistButton");
        await AnswerDialog(page, L("Create"), typed: "Viaje");

        var rows = Rows<PlaylistRow>(page, "PlaylistsView");
        Assert.Contains(rows, r => r.Name == "Viaje" && r.CanEdit && r.Icon == "ic_playlists.png");
        Assert.True(Named<CollectionView>(page, "PlaylistsView").IsVisible);
        Assert.False(Named<VisualElement>(page, "NoPlaylistsPanel").IsVisible);

        // Repetida: se avisa. Vacia: no se crea nada.
        Click(page, "NewPlaylistButton");
        await AnswerDialog(page, L("Create"), typed: "viaje");
        Assert.Equal(L("PlaylistExists"), Toast.Last);
        Click(page, "NewPlaylistButton");
        await AnswerDialog(page, L("Create"), typed: "   ");
        Assert.Single(Playlists.Playlists, p => !p.IsFavorites);
    }

    [Fact]
    public async Task Favoritas_lleva_corazon_y_no_se_edita()
    {
        SeedSongs();
        Playlists.ToggleFavorite(1);
        var page = await OpenAsync();

        var favorites = Rows<PlaylistRow>(page, "PlaylistsView").Single(p => p.Id == Playlist.FavoritesId);

        Assert.Equal("ic_favorite_filled.png", favorites.Icon);
        Assert.False(favorites.CanEdit);
        Assert.Equal(L("SongCountOne"), favorites.Subtitle);
    }

    [Fact]
    public async Task Una_lista_se_renombra_y_se_borra_desde_su_menu()
    {
        var viaje = Playlists.Create("Viaje")!;
        Playlists.Create("Casa");
        var page = await OpenAsync();
        Click(page, "PlaylistsTabButton");
        PlaylistRow Row(string id) => Rows<PlaylistRow>(page, "PlaylistsView").Single(p => p.Id == id);

        Invoke(page, "OnPlaylistMenuClicked", RowSender(Row(viaje.Id)), EventArgs.Empty);
        await AnswerDialog(page, L("RenamePlaylistTitle"));
        await AnswerDialog(page, L("Save"), typed: "Vacaciones");
        Assert.Equal("Vacaciones", Playlists.Find(viaje.Id)!.Name);

        Invoke(page, "OnPlaylistMenuClicked", RowSender(Row(viaje.Id)), EventArgs.Empty);
        await AnswerDialog(page, L("RenamePlaylistTitle"));
        await AnswerDialog(page, L("Save"), typed: "Casa");
        Assert.Equal(L("PlaylistExists"), Toast.Last);

        Invoke(page, "OnPlaylistMenuClicked", RowSender(Row(viaje.Id)), EventArgs.Empty);
        await AnswerDialog(page, L("Delete"));
        await AnswerDialog(page, L("Cancel"));
        Assert.NotNull(Playlists.Find(viaje.Id));

        Invoke(page, "OnPlaylistMenuClicked", RowSender(Row(viaje.Id)), EventArgs.Empty);
        await AnswerDialog(page, L("Delete"));
        var text = await AnswerDialog(page, L("Delete"));
        Assert.Contains("Vacaciones", text);
        Assert.Null(Playlists.Find(viaje.Id));
        Assert.Equal(L("PlaylistDeleted"), Toast.Last);
    }

    [Fact]
    public async Task Con_la_busqueda_en_linea_se_rellenan_las_fotos_que_faltan()
    {
        SeedSongs();
        Settings.OnlineArtistInfo = true;
        ArtistInfo.Info["Grupo A"] = new ArtistInfo("/cache/a.jpg", "Un grupo");
        ArtistInfo.Info["Grupo B"] = new ArtistInfo(null, "Solo texto");

        var page = await OpenAsync();

        var a = Rows<ArtistRow>(page, "ArtistsView").Single(r => r.Name == "Grupo A");
        Assert.Equal("/cache/a.jpg", Assert.IsType<FileImageSource>(a.Image).File);
        Assert.Equal("Un grupo", Library.FindArtist("Grupo A")!.Description);
        Assert.Equal("Solo texto", Library.FindArtist("Grupo B")!.Description);
    }

    [Fact]
    public async Task Cambiar_de_idioma_repinta_los_textos()
    {
        var page = await OpenAsync();

        Loc.SetLanguage("en");

        Assert.Equal(L("LibraryTitle"), page.Title);
        Assert.Equal("Library", page.Title);
    }

    [Fact]
    public async Task Al_irse_deja_de_escuchar_los_cambios()
    {
        SeedSongs();
        var page = await OpenAsync();
        Disappear(page);

        Playlists.Create("Despues");

        Assert.DoesNotContain(Rows<PlaylistRow>(page, "PlaylistsView"), p => p.Name == "Despues");
    }

    [Fact]
    public async Task Si_hay_version_nueva_se_avisa_al_abrir()
    {
        UpdateFeed = "{\"version\":\"2999.1.1.0\",\"url\":\"https://example.org/apk\"}";
        var page = new LibraryPage();
        Appear(page);

        var text = await AnswerDialog(page, L("UpdateLater"));
        Assert.Contains("2999.1.1.0", text);
    }

    // ==================================================================================
    //  Seleccion multiple (SongSelection y SelectionBar)
    // ==================================================================================

    [Fact]
    public async Task Mantener_pulsado_entra_en_seleccion_y_los_toques_marcan()
    {
        SeedSongs();
        var page = await OpenAsync();
        var rows = Rows<SongRow>(page, "SongsView");
        var bar = Named<SelectionBar>(page, "Selection");

        Invoke(page, "OnSongLongPressed", RowSender(rows[0]), EventArgs.Empty);
        Assert.True(bar.IsVisible);
        Assert.True(rows[0].IsSelected);
        Assert.Equal(L("SelectedCountOne"), Named<Label>(bar, "CountLabel").Text);

        Invoke(page, "OnSongTapped", RowSender(rows[1]), EventArgs.Empty);
        Assert.True(rows[1].IsSelected);
        Assert.Empty(Playback.Calls);
        Assert.Equal(Loc.Format("SelectedCountMany", 2), Named<Label>(bar, "CountLabel").Text);

        // Otra pulsacion larga sobre una marcada la desmarca; sin nada marcado las acciones se apagan.
        Invoke(page, "OnSongLongPressed", RowSender(rows[0]), EventArgs.Empty);
        Invoke(page, "OnSongTapped", RowSender(rows[1]), EventArgs.Empty);
        Assert.False(Named<ImageButton>(bar, "PlayButton").IsEnabled);

        Assert.True((bool)Invoke(page, "OnBackButtonPressed")!);
        Assert.False(bar.IsVisible);
        Assert.All(rows, r => Assert.False(r.IsSelected));
    }

    [Fact]
    public async Task Marcar_todo_y_reproducir_la_seleccion()
    {
        SeedSongs();
        var page = await OpenAsync();
        var rows = Rows<SongRow>(page, "SongsView");
        var bar = Named<SelectionBar>(page, "Selection");
        Playback.Shuffle = true;

        Invoke(page, "OnSongLongPressed", RowSender(rows[2]), EventArgs.Empty);
        Invoke(bar, "OnSelectAllClicked", null, EventArgs.Empty);
        Assert.All(rows, r => Assert.True(r.IsSelected));
        Invoke(bar, "OnSelectAllClicked", null, EventArgs.Empty);
        Assert.All(rows, r => Assert.False(r.IsSelected));

        // Sin nada marcado, reproducir no hace nada.
        Invoke(bar, "OnPlayClicked", null, EventArgs.Empty);
        Assert.Empty(Playback.Calls);

        Invoke(page, "OnSongTapped", RowSender(rows[3]), EventArgs.Empty);
        Invoke(page, "OnSongTapped", RowSender(rows[1]), EventArgs.Empty);
        Invoke(bar, "OnPlayClicked", null, EventArgs.Empty);

        Assert.False(Playback.Shuffle);
        Assert.Equal([rows[1].Song.Id, rows[3].Song.Id], Playback.LastPlay!.Value.Queue.Select(s => s.Id));
        Assert.False(bar.IsVisible);
    }

    [Fact]
    public async Task Cambiar_de_seccion_o_de_filtro_sale_de_la_seleccion()
    {
        SeedSongs();
        var page = await OpenAsync();
        var bar = Named<SelectionBar>(page, "Selection");

        Invoke(page, "OnSongLongPressed", RowSender(Rows<SongRow>(page, "SongsView")[0]), EventArgs.Empty);
        Click(page, "ArtistsTabButton");
        Assert.False(bar.IsVisible);

        Invoke(page, "OnSongLongPressed", RowSender(Rows<SongRow>(page, "SongsView")[0]), EventArgs.Empty);
        Invoke(bar, "OnCloseClicked", null, EventArgs.Empty);
        Assert.False(bar.IsVisible);
    }

    [Fact]
    public async Task La_seleccion_se_anade_a_listas()
    {
        SeedSongs();
        var page = await OpenAsync();
        var rows = Rows<SongRow>(page, "SongsView");
        var bar = Named<SelectionBar>(page, "Selection");

        Invoke(bar, "OnAddToPlaylistClicked", null, EventArgs.Empty);
        await Settle();
        Assert.Empty(page.Navigation.ModalStack);

        Invoke(page, "OnSongLongPressed", RowSender(rows[0]), EventArgs.Empty);
        Invoke(page, "OnSongTapped", RowSender(rows[1]), EventArgs.Empty);
        Invoke(bar, "OnAddToPlaylistClicked", null, EventArgs.Empty);
        await Settle();

        var picker = Pushed<PlaylistPickerPage>(page);
        Assert.Equal(Loc.Format("SongCountMany", 2), Named<Label>(picker, "HeaderSubtitle").Text);
        Assert.False(bar.IsVisible);
    }

    [Fact]
    public async Task Fuera_de_una_lista_mas_solo_ofrece_borrar_y_borra_con_confirmacion()
    {
        SeedSongs();
        Playlists.ToggleFavorite(1);
        var page = await OpenAsync();
        var rows = Rows<SongRow>(page, "SongsView");
        var bar = Named<SelectionBar>(page, "Selection");
        Assert.Equal(1, rows[0].Song.Id);

        Invoke(bar, "OnMoreClicked", null, EventArgs.Empty);
        await Settle();
        Assert.False(DialogOpen(page));

        Invoke(page, "OnSongLongPressed", RowSender(rows[0]), EventArgs.Empty);
        Invoke(bar, "OnMoreClicked", null, EventArgs.Empty);
        await Settle();
        Assert.DoesNotContain(L("RemoveFromPlaylist"), DialogOptions(page));
        await AnswerDialog(page, L("ActionDelete"));
        var text = await AnswerDialog(page, L("Delete"));

        Assert.Contains(Loc.Format("DeleteSongsMessage", 1), text);
        Assert.Equal(Loc.Format("SongsDeleted", 1), Toast.Last);
        Assert.False(Playlists.IsFavorite(rows[0].Song.Id));
        Assert.Equal(3, Library.Songs.Count);
    }

    [Theory]
    [InlineData(DeleteOutcome.Cancelled, "DeleteCancelled")]
    [InlineData(DeleteOutcome.Failed, "DeleteFailed")]
    public async Task Borrar_la_seleccion_cancelado_o_fallido_lo_dice(DeleteOutcome outcome, string key)
    {
        SeedSongs();
        Store.DeleteResult = outcome;
        var page = await OpenAsync();
        var bar = Named<SelectionBar>(page, "Selection");

        Invoke(page, "OnSongLongPressed", RowSender(Rows<SongRow>(page, "SongsView")[0]), EventArgs.Empty);
        Invoke(bar, "OnMoreClicked", null, EventArgs.Empty);
        await AnswerDialog(page, L("ActionDelete"));
        await AnswerDialog(page, L("Delete"));

        Assert.Equal(L(key), Toast.Last);
        Assert.Equal(4, Library.Songs.Count);
        Assert.False(bar.IsVisible);
    }

    [Fact]
    public async Task Borrar_la_seleccion_se_puede_pensar_dos_veces()
    {
        SeedSongs();
        var page = await OpenAsync();
        var bar = Named<SelectionBar>(page, "Selection");

        Invoke(page, "OnSongLongPressed", RowSender(Rows<SongRow>(page, "SongsView")[0]), EventArgs.Empty);
        Invoke(bar, "OnMoreClicked", null, EventArgs.Empty);
        await AnswerDialog(page, L("ActionDelete"));
        await AnswerDialog(page, L("Cancel"));

        Assert.Empty(Store.Deletes);
        Assert.True(bar.IsVisible);
    }

    // ==================================================================================
    //  Menu de una cancion (SongMenu)
    // ==================================================================================

    private async Task<(LibraryPage Page, SongRow Row)> MenuAsync(long songId, string option)
    {
        SeedSongs();
        var page = await OpenAsync();
        var row = Rows<SongRow>(page, "SongsView").Single(r => r.Song.Id == songId);
        Invoke(page, "OnSongMenuClicked", RowSender(row), EventArgs.Empty);
        await AnswerDialog(page, option);
        return (page, row);
    }

    [Fact]
    public async Task Menu_reproducir_arma_la_cola_de_la_lista()
    {
        await MenuAsync(2, L("ActionPlay"));
        Assert.Equal(2, Playback.Current!.Id);
        Assert.Equal(4, Playback.Queue.Count);
    }

    [Fact]
    public async Task Menu_favorita_la_pone_y_la_quita()
    {
        await MenuAsync(1, L("ActionAddFavorite"));
        Assert.True(Playlists.IsFavorite(1));
        Assert.Equal(L("FavoriteAdded"), Toast.Last);
    }

    [Fact]
    public async Task Menu_quitar_de_favoritas_si_ya_lo_era()
    {
        Playlists.ToggleFavorite(1);
        await MenuAsync(1, L("ActionRemoveFavorite"));
        Assert.False(Playlists.IsFavorite(1));
        Assert.Equal(L("FavoriteRemoved"), Toast.Last);
    }

    [Fact]
    public async Task Menu_abre_las_listas_la_ficha_y_el_editor()
    {
        var (page, _) = await MenuAsync(1, L("ActionAddToPlaylist"));
        Assert.Equal("Alfa", Named<Label>(Pushed<PlaylistPickerPage>(page), "HeaderSubtitle").Text);

        var row = Rows<SongRow>(page, "SongsView").Single(r => r.Song.Id == 1);
        Invoke(page, "OnSongMenuClicked", RowSender(row), EventArgs.Empty);
        await AnswerDialog(page, L("ActionSongInfo"));
        Pushed<SongInfoPage>(page);

        Invoke(page, "OnSongMenuClicked", RowSender(row), EventArgs.Empty);
        await AnswerDialog(page, L("ActionEditTags"));
        Pushed<SongEditPage>(page);
    }

    [Fact]
    public async Task Menu_ir_al_grupo_navega_si_la_cancion_tiene_grupo()
    {
        var (page, _) = await MenuAsync(3, L("ActionGoToArtist"));
        Assert.Equal("Grupo B", Navigations.Single().Parameters![ArtistPage.NameParameter]);

        var unknown = Rows<SongRow>(page, "SongsView").Single(r => r.Song.Id == 4);
        Invoke(page, "OnSongMenuClicked", RowSender(unknown), EventArgs.Empty);
        await AnswerDialog(page, L("ActionGoToArtist"));
        Assert.Single(Navigations);
    }

    [Fact]
    public async Task Menu_borrar_pregunta_y_quita_la_cancion_de_todas_las_listas()
    {
        Playlists.ToggleFavorite(2);
        var (page, _) = await MenuAsync(2, L("ActionDelete"));
        var text = await AnswerDialog(page, L("Delete"));

        Assert.Contains("Beta", text);
        Assert.Equal(L("SongDeleted"), Toast.Last);
        Assert.False(Playlists.IsFavorite(2));
        Assert.Null(Library.FindById(2));
    }

    [Theory]
    [InlineData(DeleteOutcome.Cancelled, "DeleteCancelled")]
    [InlineData(DeleteOutcome.Failed, "DeleteFailed")]
    public async Task Menu_borrar_cancelado_o_fallido_lo_dice(DeleteOutcome outcome, string key)
    {
        Store.DeleteResult = outcome;
        var (page, _) = await MenuAsync(1, L("ActionDelete"));
        await AnswerDialog(page, L("Delete"));
        Assert.Equal(L(key), Toast.Last);
    }

    [Fact]
    public async Task Menu_borrar_sin_confirmar_no_borra_y_cancelar_el_menu_no_hace_nada()
    {
        var (page, row) = await MenuAsync(1, L("ActionDelete"));
        await AnswerDialog(page, L("Cancel"));

        Invoke(page, "OnSongMenuClicked", RowSender(row), EventArgs.Empty);
        await AnswerDialog(page, L("Cancel"));

        Assert.Empty(Store.Deletes);
        Assert.Empty(Playback.Calls.Where(c => c == "play"));
        Assert.Empty(Toast.Messages);
    }

    // ==================================================================================
    //  Minirreproductor
    // ==================================================================================

    [Fact]
    public async Task El_minirreproductor_ensena_lo_que_suena_y_manda_al_servicio()
    {
        Store.AlbumsWithArt.Add(10);
        SeedSongs();
        await ScanAsync();
        Playback.Current = Library.FindById(1);
        Playback.IsPlaying = true;
        Playback.Duration = TimeSpan.FromSeconds(200);
        Playback.Position = TimeSpan.FromSeconds(50);
        var page = await OpenAsync();
        var mini = Named<MiniPlayerView>(page, "MiniPlayer");

        Assert.True(mini.IsVisible);
        Assert.Equal("Alfa", Named<Label>(mini, "TitleLabel").Text);
        Assert.Equal("Grupo A", Named<Label>(mini, "ArtistLabel").Text);
        Assert.True(Named<Image>(mini, "Artwork").IsVisible);
        Assert.Equal("ic_pause_w.png", ((FileImageSource)Named<ImageButton>(mini, "PlayPauseButton").Source).File);
        Assert.Equal(0.25, Named<ProgressBar>(mini, "Progress").Progress, 3);

        Playback.Position = TimeSpan.FromSeconds(100);
        Dispatcher.TickAll();
        Assert.Equal(0.5, Named<ProgressBar>(mini, "Progress").Progress, 3);

        Invoke(mini, "OnPlayPauseClicked", null, EventArgs.Empty);
        Invoke(mini, "OnNextClicked", null, EventArgs.Empty);
        Invoke(mini, "OnPreviousClicked", null, EventArgs.Empty);
        Invoke(mini, "OnOpenNowPlaying", null, new TappedEventArgs(null));
        await Settle();
        Assert.Equal(["toggle", "next", "previous"], Playback.Calls.Where(c => c != "prepare"));
        Assert.Equal("//NowPlayingPage", Navigations.Single().Route);

        // Una cancion sin nada: textos de reserva y sin caratula vieja encima.
        Playback.Current = Songs.Make(77);
        Playback.IsPlaying = false;
        Playback.Duration = TimeSpan.Zero;
        Playback.Raise();
        Assert.Equal(L("UnknownTitle"), Named<Label>(mini, "TitleLabel").Text);
        Assert.Equal(L("UnknownArtist"), Named<Label>(mini, "ArtistLabel").Text);
        Assert.False(Named<Image>(mini, "Artwork").IsVisible);
        Assert.Equal(0, Named<ProgressBar>(mini, "Progress").Progress);

        Disappear(page);
        Playback.Current = null;
        Playback.Raise();
        Assert.True(mini.IsVisible);
        Assert.All(Dispatcher.Timers, t => Assert.False(t.IsRunning));
    }

    [Fact]
    public async Task Sin_nada_cargado_el_minirreproductor_no_se_ve()
    {
        var page = await OpenAsync();
        Assert.False(Named<MiniPlayerView>(page, "MiniPlayer").IsVisible);
    }
}
