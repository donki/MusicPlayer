using System.Reflection;
using MusicPlayer.Controls;
using MusicPlayer.Helpers;
using MusicPlayer.Models;
using MusicPlayer.Pages;
using MusicPlayer.Services;

namespace MusicPlayer.Tests;

/// <summary>La ficha de un grupo: canciones, foto y reseña, renombrar y poner foto a mano.</summary>
[Collection(PaginasCollection.Name)]
public sealed class ArtistPageTests : PageHost
{
    private async Task<ArtistPage> OpenAsync(string name = "Grupo A")
    {
        Store.Add(1, "Alfa", "Grupo A", "Disco", albumId: 10);
        Store.Add(2, "", "Grupo A", "");
        Store.Add(3, "Gamma", "Grupo B");
        await ScanAsync();
        var page = new ArtistPage();
        page.ApplyQueryAttributes(new Dictionary<string, object> { [ArtistPage.NameParameter] = name });
        Appear(page);
        await Settle();
        return page;
    }

    [Fact]
    public async Task Ensena_las_canciones_del_grupo_y_explica_por_que_no_hay_foto()
    {
        var page = await OpenAsync();

        Assert.Equal("Grupo A", page.Title);
        Assert.Equal("Grupo A", Named<Label>(page, "ArtistNameLabel").Text);
        Assert.Equal(Loc.Format("SongCountMany", 2), Named<Label>(page, "ArtistCountLabel").Text);
        var rows = Rows<SongRow>(page, "SongsView");
        // Dentro del grupo, por album: la que no tiene va primero.
        Assert.Equal(["2", "Alfa"], rows.Select(r => r.Title));
        Assert.Equal([L("UnknownAlbum"), "Disco"], rows.Select(r => r.Subtitle));
        Assert.True(Named<VisualElement>(page, "LookupHintCard").IsVisible);
        Assert.Equal(L("PlayAll"), Named<Button>(page, "PlayAllButton").Text);
        Assert.False(Named<Label>(page, "ArtistBioLabel").IsVisible);
        Assert.Empty(ArtistInfo.Requests);
    }

    [Fact]
    public async Task Un_grupo_que_ya_no_existe_se_queda_vacio()
    {
        var page = await OpenAsync("Nadie");

        Assert.Empty(Rows<SongRow>(page, "SongsView"));
        Assert.Equal(Loc.Format("SongCountMany", 0), Named<Label>(page, "ArtistCountLabel").Text);

        Click(page, "PlayAllButton");
        Click(page, "ShuffleAllButton");
        Invoke(page, "OnRefreshInfoClicked", null, EventArgs.Empty);
        Invoke(page, "OnRenameGroupClicked", null, EventArgs.Empty);
        Invoke(page, "OnArtClicked", null, EventArgs.Empty);
        await Settle();
        Assert.Empty(Playback.Calls);
        Assert.False(DialogOpen(page));
    }

    [Fact]
    public async Task Activar_la_busqueda_trae_la_foto_y_la_resena_y_se_despliega()
    {
        ArtistInfo.Info["Grupo A"] = new ArtistInfo("/cache/a.jpg", "Una reseña larga");
        var page = await OpenAsync();

        Click(page, "EnableLookupButton");
        await Settle();

        Assert.True(Settings.OnlineArtistInfo);
        Assert.False(Named<VisualElement>(page, "LookupHintCard").IsVisible);
        var bio = Named<Label>(page, "ArtistBioLabel");
        Assert.Equal("Una reseña larga", bio.Text);
        Assert.True(bio.IsVisible);
        Assert.Equal(3, bio.MaxLines);
        Assert.True(Named<Label>(page, "ArtistSourceLabel").IsVisible);
        Assert.Equal("/cache/a.jpg", ((FileImageSource)Named<Image>(page, "ArtistImage").Source).File);

        Click(page, "BioToggleButton");
        Assert.Equal(-1, bio.MaxLines);
        Assert.Equal("ic_close.png", ((FileImageSource)Named<ImageButton>(page, "BioToggleButton").Source).File);
        Click(page, "BioToggleButton");
        Assert.Equal(3, bio.MaxLines);
    }

    [Fact]
    public async Task Sin_nada_en_linea_la_ficha_no_cambia()
    {
        Settings.OnlineArtistInfo = true;
        var page = await OpenAsync();

        Assert.Single(ArtistInfo.Requests);
        Assert.False(Named<Label>(page, "ArtistBioLabel").IsVisible);
    }

    [Fact]
    public async Task Reproducir_todo_en_orden_o_en_aleatorio_y_tocar_una_cancion()
    {
        var page = await OpenAsync();
        Playback.Shuffle = true;

        Click(page, "PlayAllButton");
        Assert.False(Playback.Shuffle);
        Assert.Equal(0, Playback.LastPlay!.Value.Index);

        Click(page, "ShuffleAllButton");
        Assert.True(Playback.Shuffle);
        Assert.Equal(2, Playback.LastPlay!.Value.Queue.Count);

        var rows = Rows<SongRow>(page, "SongsView");
        Invoke(page, "OnSongTapped", RowSender(rows[1]), EventArgs.Empty);
        Assert.Equal(1, Playback.LastPlay!.Value.Index);

        Invoke(page, "OnSongLongPressed", RowSender(rows[0]), EventArgs.Empty);
        Invoke(page, "OnSongTapped", RowSender(rows[1]), EventArgs.Empty);
        Assert.Equal(3, Playback.Calls.Count);
        Assert.True((bool)Invoke(page, "OnBackButtonPressed")!);
        Assert.False((bool)Invoke(page, "OnBackButtonPressed")!);

        Invoke(page, "OnSongTapped", new Label(), EventArgs.Empty);
        Invoke(page, "OnSongLongPressed", new Label(), EventArgs.Empty);
        Invoke(page, "OnSongMenuClicked", new Label(), EventArgs.Empty);
        Assert.Equal(3, Playback.Calls.Count);
    }

    [Fact]
    public async Task El_menu_de_una_cancion_del_grupo_reproduce_desde_ella()
    {
        var page = await OpenAsync();
        Invoke(page, "OnSongMenuClicked", RowSender(Rows<SongRow>(page, "SongsView")[1]), EventArgs.Empty);
        await AnswerDialog(page, L("ActionPlay"));
        Assert.Equal(1, Playback.LastPlay!.Value.Index);
    }

    [Fact]
    public async Task Actualizar_la_ficha_con_la_busqueda_apagada_lo_explica()
    {
        var page = await OpenAsync();
        Named<VisualElement>(page, "LookupHintCard").IsVisible = false;

        Click(page, "RefreshInfoButton");
        await Settle();

        Assert.True(Named<VisualElement>(page, "LookupHintCard").IsVisible);
        Assert.Equal(L("ArtistLookupDisabled"), Toast.Last);
        Assert.Empty(ArtistInfo.Requests);
    }

    [Fact]
    public async Task Actualizar_la_ficha_fuerza_la_consulta_y_dice_lo_que_encontro()
    {
        Settings.OnlineArtistInfo = true;
        var page = await OpenAsync();

        Click(page, "RefreshInfoButton");
        await Settle();
        Assert.Equal(("Grupo A", true), ArtistInfo.Requests[^1]);
        Assert.Equal(L("InfoNotFound"), Toast.Last);

        ArtistInfo.Info["Grupo A"] = new ArtistInfo(null, "Ahora si");
        Click(page, "RefreshInfoButton");
        await Settle();
        Assert.Equal(L("InfoUpdated"), Toast.Last);
        Assert.Equal("Ahora si", Named<Label>(page, "ArtistBioLabel").Text);
        Assert.True(Named<ImageButton>(page, "RefreshInfoButton").IsEnabled);
        Assert.False(Named<ActivityIndicator>(page, "InfoBusy").IsRunning);
    }

    [Fact]
    public async Task Renombrar_el_grupo_corrige_el_campo_que_da_el_nombre_en_cada_cancion()
    {
        Store.Add(11, "Por artista del album", "Otro", albumArtist: "Grupo A");
        Store.Add(12, "Por compositor", "", composer: "Grupo A");
        var page = await OpenAsync();

        Click(page, "RenameButton");
        await AnswerDialog(page, L("Save"), typed: "  Grupo Nuevo  ");

        Assert.Equal(4, Store.Updates.Count);
        Assert.Equal("Grupo Nuevo", Store.Updates.Single(u => u.SongId == 1).Tags.Artist);
        Assert.Equal("Grupo Nuevo", Store.Updates.Single(u => u.SongId == 11).Tags.AlbumArtist);
        Assert.Equal("Otro", Store.Updates.Single(u => u.SongId == 11).Tags.Artist);
        Assert.Equal("Grupo Nuevo", Store.Updates.Single(u => u.SongId == 12).Tags.Composer);
        Assert.Equal(Loc.Format("GroupRenamed", 4), Toast.Last);
        Assert.Equal("//LibraryPage", Navigations.Single().Route);
        Assert.NotNull(Library.FindArtist("Grupo Nuevo"));
    }

    [Fact]
    public async Task Agrupando_por_compositor_se_corrige_el_compositor()
    {
        Settings.PreferComposer = true;
        Store.Add(21, "Obra", "Interprete", composer: "Grupo A");
        var page = await OpenAsync();

        Click(page, "RenameButton");
        await AnswerDialog(page, L("Save"), typed: "Autor");

        Assert.Equal("Autor", Store.Updates.Single(u => u.SongId == 21).Tags.Composer);
        Assert.Equal("Interprete", Store.Updates.Single(u => u.SongId == 21).Tags.Artist);
    }

    [Fact]
    public async Task Renombrar_con_el_mismo_nombre_o_vacio_no_hace_nada()
    {
        var page = await OpenAsync();

        Click(page, "RenameButton");
        await AnswerDialog(page, L("Save"), typed: "Grupo A");
        Click(page, "RenameButton");
        await AnswerDialog(page, L("Cancel"));

        Assert.Empty(Store.Updates);
        Assert.Empty(Navigations);
    }

    [Fact]
    public async Task La_foto_desde_una_direccion_se_guarda_y_se_ve()
    {
        CustomArt.Downloads["https://img.example/a.jpg"] = [1, 2, 3];
        var page = await OpenAsync();

        Click(page, "ArtButton");
        var options = DialogOptions(page);
        Assert.DoesNotContain(L("ArtRemove"), options);
        await AnswerDialog(page, L("ArtFromUrl"));
        await AnswerDialog(page, L("Ok"), typed: "https://img.example/a.jpg");

        Assert.Equal("/data/art/artist-Grupo A.jpg", CustomArt.ForArtist("Grupo A"));
        Assert.Equal(L("ArtSaved"), Toast.Last);
        Assert.Equal("/data/art/artist-Grupo A.jpg", Library.FindArtist("Grupo A")!.ImagePath);
    }

    [Fact]
    public async Task Una_direccion_que_no_es_una_imagen_lo_dice_y_vacia_no_hace_nada()
    {
        var page = await OpenAsync();

        Click(page, "ArtButton");
        await AnswerDialog(page, L("ArtFromUrl"));
        await AnswerDialog(page, L("Ok"), typed: "https://no.example/x");
        var text = await AnswerDialog(page, L("Ok"));
        Assert.Contains(L("ArtFailed"), text);

        Click(page, "ArtButton");
        await AnswerDialog(page, L("ArtFromUrl"));
        await AnswerDialog(page, L("Ok"), typed: " ");
        Assert.False(DialogOpen(page));
        Assert.Null(CustomArt.ForArtist("Grupo A"));
    }

    [Fact]
    public async Task Sin_galeria_disponible_se_avisa_en_vez_de_fallar()
    {
        var page = await OpenAsync();

        Click(page, "ArtButton");
        await AnswerDialog(page, L("ArtFromDevice"));
        var text = await AnswerDialog(page, L("Ok"));

        Assert.Contains(L("ArtFailed"), text);
    }

    [Fact]
    public async Task Buscar_la_foto_abre_el_navegador_y_quitarla_vuelve_a_la_de_antes()
    {
        CustomArt.Artists["Grupo A"] = "/data/art/vieja.jpg";
        var page = await OpenAsync();

        Click(page, "ArtButton");
        await AnswerDialog(page, L("ArtSearchGoogle"));
        Assert.Contains("q=Grupo%20A", Browser.Opened[^1].AbsoluteUri);

        Click(page, "ArtButton");
        await AnswerDialog(page, L("ArtRemove"));
        Assert.Null(CustomArt.ForArtist("Grupo A"));
        Assert.Null(Library.FindArtist("Grupo A")!.ImagePath);

        Click(page, "ArtButton");
        await AnswerDialog(page, L("Cancel"));
    }
}

/// <summary>Reproduciendo: lo que suena, la barra de progreso y los botones.</summary>
[Collection(PaginasCollection.Name)]
public sealed class NowPlayingPageTests : PageHost
{
    private readonly Song _song = Songs.Make(5, "Tema", "Grupo", "Disco", path: "/m/tema.flac", seconds: 200);

    private NowPlayingPage Open(bool withSong = true)
    {
        if (withSong)
        {
            Playback.Current = _song;
            Playback.Queue = [Songs.Make(4), _song];
            Playback.QueueIndex = 1;
            Playback.Duration = _song.Duration;
            Playback.Position = TimeSpan.FromSeconds(50);
        }

        var page = new NowPlayingPage();
        Appear(page);
        return page;
    }

    [Fact]
    public void Sin_nada_sonando_invita_a_ir_a_la_biblioteca()
    {
        var page = Open(withSong: false);

        Assert.True(Named<VisualElement>(page, "EmptyPanel").IsVisible);
        Assert.False(Named<VisualElement>(page, "PlayerLayout").IsVisible);
        Assert.Equal(L("NothingPlayingTitle"), Named<Label>(page, "EmptyTitle").Text);

        Click(page, "GoToLibraryButton");
        Assert.Equal("//LibraryPage", Navigations.Single().Route);

        foreach (var handler in new[] { "OnFavoriteClicked", "OnInfoClicked", "OnAddToPlaylistClicked", "OnDeleteClicked" })
            Invoke(page, handler, null, EventArgs.Empty);
        Assert.Empty(page.Navigation.ModalStack);
        Assert.Empty(Toast.Messages);
    }

    [Fact]
    public void Ensena_la_cancion_con_su_posicion_en_la_cola()
    {
        var page = Open();

        Assert.Equal(L("NowPlayingTitle"), page.Title);
        Assert.Equal("Tema", Named<Label>(page, "TitleLabel").Text);
        Assert.Equal("Grupo", Named<Label>(page, "ArtistLabel").Text);
        Assert.Equal("Disco · FLAC", Named<Label>(page, "AlbumLabel").Text);
        Assert.Equal(Loc.Format("QueuePositionFormat", 2, 2), Named<Label>(page, "QueueLabel").Text);
        Assert.Equal("0:50", Named<Label>(page, "ElapsedLabel").Text);
        Assert.Equal("3:20", Named<Label>(page, "DurationLabel").Text);
        Assert.Equal(0.25, Named<Slider>(page, "ProgressSlider").Value, 3);
        Assert.Equal("ic_play_w.png", ((FileImageSource)Named<ImageButton>(page, "PlayPauseButton").Source).File);
        Assert.Equal(0.4, Named<ImageButton>(page, "ShuffleButton").Opacity);
        Assert.Equal(0.4, Named<ImageButton>(page, "RepeatButton").Opacity);
        Assert.Equal("ic_favorite.png", ((FileImageSource)Named<ImageButton>(page, "FavoriteButton").Source).File);
        Assert.False(Named<Image>(page, "Artwork").IsVisible);
    }

    [Fact]
    public void Una_cancion_sin_etiquetas_usa_los_textos_de_reserva()
    {
        Playback.Current = Songs.Make(9);
        var page = Open(withSong: false);

        Assert.Equal(L("UnknownTitle"), Named<Label>(page, "TitleLabel").Text);
        Assert.Equal(L("UnknownArtist"), Named<Label>(page, "ArtistLabel").Text);
        Assert.Equal(L("UnknownAlbum"), Named<Label>(page, "AlbumLabel").Text);
        Assert.Equal(string.Empty, Named<Label>(page, "QueueLabel").Text);
        Assert.Equal(0, Named<Slider>(page, "ProgressSlider").Value);

        Playback.Current = Songs.Make(10, album: "Solo disco");
        Playback.Raise();
        Assert.Equal("Solo disco", Named<Label>(page, "AlbumLabel").Text);
    }

    [Fact]
    public void El_reloj_mueve_la_barra_salvo_mientras_se_arrastra()
    {
        var page = Open();
        var slider = Named<Slider>(page, "ProgressSlider");

        Playback.Position = TimeSpan.FromSeconds(100);
        Dispatcher.TickAll();
        Assert.Equal(0.5, slider.Value, 3);

        Invoke(page, "OnSeekStarted", null, EventArgs.Empty);
        Playback.Position = TimeSpan.FromSeconds(150);
        Dispatcher.TickAll();
        Assert.Equal(0.5, slider.Value, 3);

        slider.Value = 0.9;
        Invoke(page, "OnSeekCompleted", null, EventArgs.Empty);
        Assert.Equal(180, Playback.LastSeek!.Value.TotalSeconds, 3);

        Disappear(page);
        Assert.All(Dispatcher.Timers, t => Assert.False(t.IsRunning));

        // Sin duracion no se salta a ninguna parte.
        Playback.Duration = TimeSpan.Zero;
        Invoke(page, "OnSeekCompleted", null, EventArgs.Empty);
        Assert.Single(Playback.Calls, "seek");
    }

    [Fact]
    public void Los_botones_de_transporte_mandan_al_servicio()
    {
        var page = Open();

        Invoke(page, "OnPlayPauseClicked", null, EventArgs.Empty);
        Invoke(page, "OnNextClicked", null, EventArgs.Empty);
        Invoke(page, "OnPreviousClicked", null, EventArgs.Empty);

        Assert.Equal(["toggle", "next", "previous"], Playback.Calls);
        Playback.Raise();
        Assert.Equal("ic_pause_w.png", ((FileImageSource)Named<ImageButton>(page, "PlayPauseButton").Source).File);
    }

    [Fact]
    public void Aleatorio_y_repetir_cambian_y_lo_dicen()
    {
        var page = Open();

        Click(page, "ShuffleButton");
        Assert.True(Playback.Shuffle);
        Assert.Equal(L("ShuffleOn"), Toast.Last);
        Assert.Equal(1, Named<ImageButton>(page, "ShuffleButton").Opacity);
        Click(page, "ShuffleButton");
        Assert.Equal(L("ShuffleOff"), Toast.Last);

        Click(page, "RepeatButton");
        Assert.Equal(RepeatMode.All, Playback.Repeat);
        Assert.Equal(L("RepeatAll"), Toast.Last);
        Click(page, "RepeatButton");
        Assert.Equal(RepeatMode.One, Playback.Repeat);
        Assert.Equal(L("RepeatOne"), Toast.Last);
        Assert.Equal("ic_repeat_one.png", ((FileImageSource)Named<ImageButton>(page, "RepeatButton").Source).File);
        Click(page, "RepeatButton");
        Assert.Equal(RepeatMode.Off, Playback.Repeat);
        Assert.Equal(L("RepeatOff"), Toast.Last);
    }

    [Fact]
    public void Favorita_se_marca_y_el_corazon_se_repinta()
    {
        var page = Open();

        Click(page, "FavoriteButton");

        Assert.True(Playlists.IsFavorite(5));
        Assert.Equal(L("FavoriteAdded"), Toast.Last);
        Assert.Equal("ic_favorite_filled.png", ((FileImageSource)Named<ImageButton>(page, "FavoriteButton").Source).File);

        Click(page, "FavoriteButton");
        Assert.Equal(L("FavoriteRemoved"), Toast.Last);
    }

    [Fact]
    public async Task Ficha_y_listas_se_abren_encima()
    {
        var page = Open();

        Invoke(page, "OnInfoClicked", null, EventArgs.Empty);
        Invoke(page, "OnAddToPlaylistClicked", null, EventArgs.Empty);
        await Settle();

        Pushed<SongInfoPage>(page);
        Pushed<PlaylistPickerPage>(page);
    }

    [Fact]
    public async Task Borrar_la_que_suena_pasa_a_la_siguiente_y_la_quita_de_las_listas()
    {
        Store.Add(5, "Tema");
        await ScanAsync();
        Playlists.ToggleFavorite(5);
        var page = Open();

        Invoke(page, "OnDeleteClicked", null, EventArgs.Empty);
        await AnswerDialog(page, L("Cancel"));
        Assert.DoesNotContain("next", Playback.Calls);

        Invoke(page, "OnDeleteClicked", null, EventArgs.Empty);
        var text = await AnswerDialog(page, L("Delete"));

        Assert.Contains("Tema", text);
        Assert.Contains("next", Playback.Calls);
        Assert.Equal(L("SongDeleted"), Toast.Last);
        Assert.False(Playlists.IsFavorite(5));
    }

    [Theory]
    [InlineData(DeleteOutcome.Cancelled, "DeleteCancelled")]
    [InlineData(DeleteOutcome.Failed, "DeleteFailed")]
    public async Task Borrar_cancelado_o_fallido_lo_dice(DeleteOutcome outcome, string key)
    {
        Store.DeleteResult = outcome;
        var page = Open();

        Invoke(page, "OnDeleteClicked", null, EventArgs.Empty);
        await AnswerDialog(page, L("Delete"));

        Assert.Equal(L(key), Toast.Last);
    }
}

/// <summary>Una lista de reproduccion: sus canciones, reproducir y quitar de ella.</summary>
[Collection(PaginasCollection.Name)]
public sealed class PlaylistPageTests : PageHost
{
    private async Task<(PlaylistPage Page, Playlist List)> OpenAsync(params long[] songIds)
    {
        Store.Add(1, "Alfa", "Grupo A");
        Store.Add(2, "Beta", "");
        Store.Add(3, "Gamma", "Grupo C");
        await ScanAsync();
        var list = Playlists.Create("Viaje")!;
        Playlists.AddSongs(songIds, [list.Id]);
        var page = new PlaylistPage();
        page.ApplyQueryAttributes(new Dictionary<string, object> { [PlaylistPage.IdParameter] = list.Id });
        Appear(page);
        return (page, list);
    }

    [Fact]
    public async Task Ensena_las_canciones_de_la_lista()
    {
        var (page, _) = await OpenAsync(3, 1, 2);

        Assert.Equal("Viaje", page.Title);
        Assert.Equal("Viaje", Named<Label>(page, "PlaylistNameLabel").Text);
        Assert.Equal(Loc.Format("SongCountMany", 3), Named<Label>(page, "PlaylistCountLabel").Text);
        var rows = Rows<SongRow>(page, "SongsView");
        Assert.Equal(["Gamma", "Alfa", "Beta"], rows.Select(r => r.Title));
        Assert.Equal(L("UnknownArtist"), rows[2].Subtitle);
        Assert.False(Named<Label>(page, "EmptyMessage").IsVisible);
        Assert.True(Named<Button>(page, "PlayAllButton").IsEnabled);
    }

    [Fact]
    public async Task Una_lista_vacia_lo_dice_y_no_deja_reproducir()
    {
        var (page, _) = await OpenAsync();

        Assert.True(Named<Label>(page, "EmptyMessage").IsVisible);
        Assert.False(Named<Button>(page, "PlayAllButton").IsEnabled);
        Click(page, "PlayAllButton");
        Click(page, "ShuffleAllButton");
        Assert.Empty(Playback.Calls);
    }

    [Fact]
    public async Task Una_sola_cancion_se_cuenta_en_singular()
    {
        var (page, _) = await OpenAsync(2);
        Assert.Equal(L("SongCountOne"), Named<Label>(page, "PlaylistCountLabel").Text);
    }

    [Fact]
    public async Task Reproducir_la_lista_en_orden_en_aleatorio_o_desde_una_cancion()
    {
        var (page, _) = await OpenAsync(3, 1, 2);
        var rows = Rows<SongRow>(page, "SongsView");

        Click(page, "PlayAllButton");
        Assert.False(Playback.Shuffle);
        Assert.Equal([3L, 1, 2], Playback.LastPlay!.Value.Queue.Select(s => s.Id));

        Click(page, "ShuffleAllButton");
        Assert.True(Playback.Shuffle);

        Invoke(page, "OnSongTapped", RowSender(rows[2]), EventArgs.Empty);
        Assert.Equal(2, Playback.LastPlay!.Value.Index);

        Invoke(page, "OnSongTapped", new Label(), EventArgs.Empty);
        Invoke(page, "OnSongLongPressed", new Label(), EventArgs.Empty);
        Invoke(page, "OnSongMenuClicked", new Label(), EventArgs.Empty);
        Assert.Equal(3, Playback.Calls.Count);
    }

    [Fact]
    public async Task El_menu_de_una_cancion_de_la_lista_la_puede_quitar_de_ella()
    {
        var (page, list) = await OpenAsync(3, 1);

        Invoke(page, "OnSongMenuClicked", RowSender(Rows<SongRow>(page, "SongsView")[0]), EventArgs.Empty);
        await AnswerDialog(page, L("RemoveFromPlaylist"));

        Assert.Equal([1L], Playlists.Find(list.Id)!.SongIds);
        Assert.Equal(["Alfa"], Rows<SongRow>(page, "SongsView").Select(r => r.Title));

        Invoke(page, "OnSongMenuClicked", RowSender(Rows<SongRow>(page, "SongsView")[0]), EventArgs.Empty);
        await AnswerDialog(page, L("ActionPlay"));
        Assert.Equal(0, Playback.LastPlay!.Value.Index);
    }

    [Fact]
    public async Task La_seleccion_quita_varias_de_la_lista_sin_borrarlas()
    {
        var (page, list) = await OpenAsync(3, 1, 2);
        var rows = Rows<SongRow>(page, "SongsView");
        var bar = Named<SelectionBar>(page, "Selection");

        Invoke(page, "OnSongLongPressed", RowSender(rows[0]), EventArgs.Empty);
        Invoke(page, "OnSongTapped", RowSender(rows[2]), EventArgs.Empty);
        Invoke(bar, "OnMoreClicked", null, EventArgs.Empty);
        await AnswerDialog(page, L("RemoveFromPlaylist"));

        Assert.Equal([1L], Playlists.Find(list.Id)!.SongIds);
        Assert.Equal(Loc.Format("RemovedFromPlaylistMany", 2), Toast.Last);
        Assert.Equal(3, Library.Songs.Count);
        Assert.False((bool)Invoke(page, "OnBackButtonPressed")!);
    }

    [Fact]
    public async Task Si_la_lista_se_borra_mientras_se_ve_se_vacia()
    {
        var (page, list) = await OpenAsync(1);

        Playlists.Delete(list.Id);

        Assert.Empty(Rows<SongRow>(page, "SongsView"));

        Disappear(page);
        Assert.All(Dispatcher.Timers, t => Assert.False(t.IsRunning));
    }
}

/// <summary>El selector de listas: pertenencia de una cancion o añadir varias.</summary>
[Collection(PaginasCollection.Name)]
public sealed class PlaylistPickerPageTests : PageHost
{
    private readonly Song _song = Songs.Make(1, "Alfa");

    [Fact]
    public async Task Con_una_cancion_marca_sus_listas_y_guardar_cambia_la_pertenencia()
    {
        var viaje = Playlists.Create("Viaje")!;
        var casa = Playlists.Create("Casa")!;
        Playlists.AddSongs([1], [viaje.Id]);
        var page = await Modal(new PlaylistPickerPage(_song));

        Assert.Equal("Alfa", Named<Label>(page, "HeaderSubtitle").Text);
        Assert.Equal(L("SelectPlaylistsHint"), Named<Label>(page, "EmptyMessage").Text);
        var rows = Rows<PlaylistChoiceRow>(page, "PlaylistsView");
        Assert.True(rows.Single(r => r.Id == viaje.Id).IsSelected);
        Assert.False(rows.Single(r => r.Id == casa.Id).IsSelected);

        rows.Single(r => r.Id == viaje.Id).IsSelected = false;
        rows.Single(r => r.Id == casa.Id).IsSelected = true;
        Click(page, "SaveButton");
        await Settle();

        Assert.Equal([casa.Id], Playlists.PlaylistIdsContaining(1).Where(id => id != Playlist.FavoritesId));
        Assert.Equal(L("AddedToPlaylistsOne"), Toast.Last);
        Assert.True(Closed(page));
    }

    [Fact]
    public async Task Sin_nada_marcado_guardar_la_saca_de_todas()
    {
        var viaje = Playlists.Create("Viaje")!;
        Playlists.AddSongs([1], [viaje.Id]);
        var page = await Modal(new PlaylistPickerPage(_song));

        Rows<PlaylistChoiceRow>(page, "PlaylistsView").ForEach(r => r.IsSelected = false);
        Click(page, "SaveButton");
        await Settle();

        Assert.Empty(Playlists.Find(viaje.Id)!.SongIds);
        Assert.Equal(L("RemovedFromPlaylists"), Toast.Last);
    }

    [Fact]
    public async Task Con_varias_solo_se_anade_y_se_cuenta()
    {
        var a = Playlists.Create("A")!;
        var b = Playlists.Create("B")!;
        Playlists.AddSongs([1], [a.Id]);
        var page = await Modal(new PlaylistPickerPage([_song, Songs.Make(2, "Beta")]));

        Assert.Equal(Loc.Format("SongCountMany", 2), Named<Label>(page, "HeaderSubtitle").Text);
        Assert.Equal(L("SelectPlaylistsHintMany"), Named<Label>(page, "EmptyMessage").Text);
        var rows = Rows<PlaylistChoiceRow>(page, "PlaylistsView");
        Assert.All(rows, r => Assert.False(r.IsSelected));

        Click(page, "SaveButton");
        await Settle();
        Assert.Equal(L("NothingAdded"), Toast.Last);

        page = await Modal(new PlaylistPickerPage([_song, Songs.Make(2, "Beta")]));
        Rows<PlaylistChoiceRow>(page, "PlaylistsView").ForEach(r => r.IsSelected = r.Id == a.Id || r.Id == b.Id);
        Click(page, "SaveButton");
        await Settle();

        Assert.Equal(Loc.Format("AddedToPlaylistsMany", 2), Toast.Last);
        Assert.Equal([1L, 2], Playlists.Find(a.Id)!.SongIds);
        Assert.Equal([1L, 2], Playlists.Find(b.Id)!.SongIds);
    }

    [Fact]
    public async Task Crear_una_lista_desde_el_selector_la_deja_marcada_sin_perder_lo_marcado()
    {
        var a = Playlists.Create("A")!;
        var page = await Modal(new PlaylistPickerPage(_song));
        Rows<PlaylistChoiceRow>(page, "PlaylistsView").Single(r => r.Id == a.Id).IsSelected = true;

        Click(page, "NewPlaylistButton");
        await AnswerDialog(page, L("Create"), typed: "Nueva");

        var rows = Rows<PlaylistChoiceRow>(page, "PlaylistsView");
        Assert.True(rows.Single(r => r.Name == "Nueva").IsSelected);
        Assert.True(rows.Single(r => r.Id == a.Id).IsSelected);

        Click(page, "NewPlaylistButton");
        await AnswerDialog(page, L("Create"), typed: "nueva");
        Assert.Equal(L("PlaylistExists"), Toast.Last);

        Click(page, "NewPlaylistButton");
        await AnswerDialog(page, L("Cancel"));
        Assert.Equal(3, Rows<PlaylistChoiceRow>(page, "PlaylistsView").Count);
    }

    [Fact]
    public async Task Sin_listas_lo_explica_y_cancelar_cierra()
    {
        // Favoritas existe siempre; sin ella no habria nada que elegir.
        foreach (var p in Playlists.Playlists.ToList())
            Playlists.Delete(p.Id);
        var page = await Modal(new PlaylistPickerPage(_song));

        if (Playlists.Playlists.Count == 0)
        {
            Assert.True(Named<VisualElement>(page, "EmptyPanel").IsVisible);
            Assert.False(Named<Button>(page, "SaveButton").IsEnabled);
        }

        Invoke(page, "OnCancelClicked", null, EventArgs.Empty);
        await Settle();
        Assert.True(Closed(page));
    }

    [Fact]
    public async Task Atras_cierra_primero_el_dialogo_abierto()
    {
        var page = await Modal(new PlaylistPickerPage(_song));
        Click(page, "NewPlaylistButton");
        await Settle();
        Assert.True(DialogOpen(page));

        Assert.True((bool)Invoke(page, "OnBackButtonPressed")!);
        await Settle();
        Assert.False(DialogOpen(page));
    }
}

/// <summary>El editor de etiquetas: rellenar, buscar en linea, guardar, deshacer y la caratula.</summary>
[Collection(PaginasCollection.Name)]
public sealed class SongEditPageTests : PageHost
{
    private async Task<(SongEditPage Page, Song Song)> OpenAsync()
    {
        Store.Add(1, "Tema", "Grupo", "Disco", path: "/m/Grupo_-_Tema.mp3", track: 3, year: 1999);
        await ScanAsync();
        var song = Library.FindById(1)!;
        return (await Modal(new SongEditPage(song)), song);
    }

    [Fact]
    public async Task Rellena_el_formulario_con_lo_que_trae_la_cancion()
    {
        var (page, _) = await OpenAsync();

        Assert.Equal(L("EditTagsTitle"), Named<Label>(page, "HeaderTitle").Text);
        Assert.Equal("Tema", Named<Entry>(page, "TitleEntry").Text);
        Assert.Equal("Grupo", Named<Entry>(page, "ArtistEntry").Text);
        Assert.Equal("Disco", Named<Entry>(page, "AlbumEntry").Text);
        Assert.Equal("3", Named<Entry>(page, "TrackEntry").Text);
        Assert.Equal("1999", Named<Entry>(page, "YearEntry").Text);
        Assert.False(Named<Button>(page, "ResetButton").IsVisible);
    }

    [Fact]
    public async Task Sin_numero_de_pista_ni_año_los_campos_quedan_vacios()
    {
        var page = await Modal(new SongEditPage(Songs.Make(9, "Suelta")));
        Assert.Equal(string.Empty, Named<Entry>(page, "TrackEntry").Text);
        Assert.Equal(string.Empty, Named<Entry>(page, "YearEntry").Text);
    }

    [Fact]
    public async Task Guardar_exige_titulo_limpia_lo_escrito_y_cierra()
    {
        var (page, _) = await OpenAsync();
        Named<Entry>(page, "TitleEntry").Text = "   ";
        Click(page, "SaveButton");
        await Settle();
        Assert.Equal(L("EditTagsNeedTitle"), Toast.Last);
        Assert.Empty(Store.Updates);

        Named<Entry>(page, "TitleEntry").Text = "  Tema bueno ";
        Named<Entry>(page, "TrackEntry").Text = "abc";
        Named<Entry>(page, "YearEntry").Text = "-5";
        Click(page, "SaveButton");
        await Settle();

        var tags = Store.Updates.Single().Tags;
        Assert.Equal("Tema bueno", tags.Title);
        Assert.Equal(0, tags.Track);
        Assert.Equal(0, tags.Year);
        Assert.Equal(L("EditTagsSaved"), Toast.Last);
        Assert.True(Closed(page));
        Assert.True(Named<Button>(page, "SaveButton").IsEnabled);
    }

    [Fact]
    public async Task Si_el_sistema_no_deja_se_guarda_solo_en_la_app_y_se_dice()
    {
        Store.UpdateAccepted = false;
        var (page, _) = await OpenAsync();

        Click(page, "SaveButton");
        await Settle();

        Assert.Equal(L("EditTagsSavedInApp"), Toast.Last);
        Assert.Equal("Tema", Tags.Find(1)!.Title);
    }

    [Fact]
    public async Task Deshacer_solo_aparece_si_hay_correccion_y_vuelve_al_fichero()
    {
        Store.Add(1, "Del fichero");
        Tags.Save(1, new SongTags("Corregido", "", "", "", "", 0, 0));
        await ScanAsync();
        var page = await Modal(new SongEditPage(Library.FindById(1)!));

        Assert.True(Named<Button>(page, "ResetButton").IsVisible);
        Click(page, "ResetButton");
        await Settle();

        Assert.Null(Tags.Find(1));
        Assert.Equal("Del fichero", Library.FindById(1)!.Title);
        Assert.Equal(L("EditTagsReverted"), Toast.Last);
        Assert.True(Closed(page));
    }

    [Fact]
    public async Task Buscar_en_linea_apagado_dice_donde_se_enciende()
    {
        Lookup.IsEnabled = false;
        var (page, _) = await OpenAsync();

        Click(page, "LookupButton");
        var text = await AnswerDialog(page, "OK");

        Assert.Contains(L("LookupNeedsOnline"), text);
        Assert.Empty(Lookup.Requests);
    }

    [Fact]
    public async Task Buscar_en_linea_sin_resultados_o_agotado_lo_dice()
    {
        var (page, _) = await OpenAsync();

        Click(page, "LookupButton");
        await Settle();
        Assert.Equal(L("LookupNoResults"), Toast.Last);
        Assert.Equal("Tema", Lookup.Requests.Single().Title);
        Assert.Equal(L("LookupInfo"), Named<Button>(page, "LookupButton").Text);
        Assert.True(Named<Button>(page, "LookupButton").IsEnabled);

        Lookup.Cancel = true;
        Click(page, "LookupButton");
        await Settle();
        Assert.Equal(2, Toast.Messages.Count(m => m == L("LookupNoResults")));
    }

    [Fact]
    public async Task Lo_encontrado_se_ensena_y_solo_se_aplica_si_se_acepta_sin_pisar_con_vacios()
    {
        Lookup.Result = new SongLookupResult("Tema (Remaster)", "", "Disco Deluxe", 2005, 0);
        var (page, _) = await OpenAsync();

        Click(page, "LookupButton");
        var text = await AnswerDialog(page, L("Cancel"));
        Assert.Contains("Tema (Remaster)", text);
        Assert.Equal("Tema", Named<Entry>(page, "TitleEntry").Text);

        Click(page, "LookupButton");
        await AnswerDialog(page, L("LookupApply"));

        Assert.Equal("Tema (Remaster)", Named<Entry>(page, "TitleEntry").Text);
        Assert.Equal("Grupo", Named<Entry>(page, "ArtistEntry").Text);
        Assert.Equal("Disco Deluxe", Named<Entry>(page, "AlbumEntry").Text);
        Assert.Equal("2005", Named<Entry>(page, "YearEntry").Text);
        Assert.Equal("3", Named<Entry>(page, "TrackEntry").Text);
        Assert.Equal(L("LookupApplied"), Toast.Last);
        Assert.Empty(Store.Updates);

        Lookup.Result = new SongLookupResult("", "Grupo Real", "", 0, 7);
        Click(page, "LookupButton");
        await AnswerDialog(page, L("LookupApply"));
        Assert.Equal("Grupo Real", Named<Entry>(page, "ArtistEntry").Text);
        Assert.Equal("7", Named<Entry>(page, "TrackEntry").Text);
    }

    [Fact]
    public async Task La_caratula_desde_una_direccion_y_quitarla()
    {
        CustomArt.Downloads["https://img.example/c.jpg"] = [1];
        var (page, _) = await OpenAsync();

        Click(page, "ArtButton");
        await AnswerDialog(page, L("ArtFromUrl"));
        await AnswerDialog(page, L("Ok"), typed: "https://img.example/c.jpg");
        Assert.Equal("/data/art/song-1.jpg", CustomArt.ForSong(1));
        Assert.Equal(L("ArtSaved"), Toast.Last);

        Click(page, "ArtButton");
        await Settle();
        Assert.Contains(L("ArtRemove"), DialogOptions(page));
        await AnswerDialog(page, L("ArtRemove"));
        Assert.Null(CustomArt.ForSong(1));

        Click(page, "ArtButton");
        await AnswerDialog(page, L("ArtFromUrl"));
        await AnswerDialog(page, L("Cancel"));
        Assert.Null(CustomArt.ForSong(1));
    }

    [Fact]
    public async Task Una_caratula_que_no_se_puede_traer_lo_dice()
    {
        var (page, _) = await OpenAsync();

        Click(page, "ArtButton");
        await AnswerDialog(page, L("ArtFromDevice"));
        Assert.Contains(L("ArtFailed"), await AnswerDialog(page, L("Ok")));

        Click(page, "ArtButton");
        await AnswerDialog(page, L("ArtFromUrl"));
        await AnswerDialog(page, L("Ok"), typed: "https://no.example/x");
        Assert.Contains(L("ArtFailed"), await AnswerDialog(page, L("Ok")));
    }

    [Fact]
    public async Task Buscar_la_caratula_usa_lo_escrito_y_si_no_hay_nada_el_fichero()
    {
        var (page, _) = await OpenAsync();
        Named<Entry>(page, "TitleEntry").Text = "Titulo nuevo";

        Click(page, "ArtButton");
        await AnswerDialog(page, L("ArtSearchGoogle"));
        Assert.Contains("q=Titulo%20nuevo%20Grupo", Browser.Opened[^1].AbsoluteUri);

        Named<Entry>(page, "TitleEntry").Text = "";
        Named<Entry>(page, "ArtistEntry").Text = "";
        Click(page, "ArtButton");
        await AnswerDialog(page, L("ArtSearchGoogle"));
        Assert.Contains("q=Grupo%20-%20Tema", Browser.Opened[^1].AbsoluteUri);
    }

    [Fact]
    public async Task Cancelar_cierra_sin_guardar_y_atras_cierra_antes_el_dialogo()
    {
        var (page, _) = await OpenAsync();

        Click(page, "ArtButton");
        await Settle();
        Assert.True((bool)Invoke(page, "OnBackButtonPressed")!);
        await Settle();
        Assert.False(DialogOpen(page));

        Invoke(page, "OnCancelClicked", null, EventArgs.Empty);
        await Settle();
        Assert.True(Closed(page));
        Assert.Empty(Store.Updates);
    }
}

/// <summary>La ficha de una cancion: datos, grupo y letra que sigue a la musica.</summary>
[Collection(PaginasCollection.Name)]
public sealed class SongInfoPageTests : PageHost
{
    private readonly Song _song = Songs.Make(5, "Tema", "Grupo", "Disco", albumId: 10, path: "/m/tema.mp3", seconds: 185, track: 4, year: 2001);

    private async Task<SongInfoPage> OpenAsync(Song? song = null)
    {
        var page = await Modal(new SongInfoPage(song ?? _song));
        Appear(page);
        await Settle();
        return page;
    }

    [Fact]
    public async Task Ensena_los_datos_de_la_pista_en_una_linea()
    {
        Store.AlbumsWithArt.Add(10);
        var page = await OpenAsync();
        // La caratula se comprueba en segundo plano y la ficha la pinta al saberse.
        await Library.AlbumArtWork;

        Assert.Equal(L("SongDetailsTitle"), Named<Label>(page, "HeaderTitle").Text);
        Assert.Equal("Tema", Named<Label>(page, "TitleLabel").Text);
        Assert.Equal("Grupo", Named<Label>(page, "ArtistLabel").Text);
        Assert.Equal("Disco", Named<Label>(page, "AlbumLabel").Text);
        Assert.Equal("2001 · #4 · MP3 · 3:05", Named<Label>(page, "DetailsLabel").Text);
        Assert.Equal("/m/tema.mp3", Named<Label>(page, "FileLabel").Text);
        Assert.True(Named<Image>(page, "Artwork").IsVisible);
    }

    [Fact]
    public async Task Sin_etiquetas_ni_grupo_usa_los_textos_de_reserva()
    {
        var page = await OpenAsync(Songs.Make(6, seconds: 61));

        Assert.Equal(L("UnknownTitle"), Named<Label>(page, "TitleLabel").Text);
        Assert.Equal(L("UnknownArtist"), Named<Label>(page, "ArtistLabel").Text);
        Assert.Equal(L("UnknownAlbum"), Named<Label>(page, "AlbumLabel").Text);
        Assert.Equal("1:01", Named<Label>(page, "DetailsLabel").Text);
        Assert.False(Named<Image>(page, "Artwork").IsVisible);
        Assert.Equal(L("ArtistSectionEmpty"), Named<Label>(page, "ArtistDescription").Text);
    }

    [Fact]
    public async Task Sin_letra_lo_dice_y_no_pone_el_reloj_en_marcha()
    {
        var page = await OpenAsync();

        Assert.True(Named<Label>(page, "LyricsEmptyLabel").IsVisible);
        Assert.Equal(L("LyricsNone"), Named<Label>(page, "LyricsEmptyLabel").Text);
        Assert.False(Named<Label>(page, "LyricsSourceLabel").IsVisible);
        Assert.Empty(Dispatcher.Timers);
        Assert.False(Named<ActivityIndicator>(page, "LyricsBusy").IsRunning);
    }

    [Fact]
    public async Task Una_letra_sin_sincronizar_se_pinta_entera()
    {
        Lyrics.Result = new Lyrics([new LyricLine(null, "Una"), new LyricLine(null, "Dos")], false, "tema.lrc");
        var page = await OpenAsync();

        Assert.Equal(["Una", "Dos"], BindableLayout.GetItemsSource(Named<VerticalStackLayout>(page, "LyricsBox")).Cast<LyricRow>().Select(r => r.Text));
        Assert.False(Named<Label>(page, "LyricsEmptyLabel").IsVisible);
        Assert.Equal(Loc.Format("LyricsFrom", "tema.lrc"), Named<Label>(page, "LyricsSourceLabel").Text);
        Assert.Empty(Dispatcher.Timers);
    }

    [Fact]
    public async Task La_letra_sincronizada_marca_la_linea_que_suena()
    {
        Lyrics.Result = new Lyrics(
            [new LyricLine(TimeSpan.FromSeconds(1), "Primera"), new LyricLine(TimeSpan.FromSeconds(5), "Segunda")], true, "etiqueta");
        Playback.Current = _song;
        Playback.Position = TimeSpan.FromSeconds(2);
        var page = await OpenAsync();
        var rows = BindableLayout.GetItemsSource(Named<VerticalStackLayout>(page, "LyricsBox")).Cast<LyricRow>().ToList();

        Assert.EndsWith(L("LyricsSynced"), Named<Label>(page, "LyricsSourceLabel").Text);
        Dispatcher.TickAll();
        await Settle();
        Assert.True(rows[0].IsCurrent);
        Assert.False(rows[1].IsCurrent);

        Playback.Position = TimeSpan.FromSeconds(6);
        Dispatcher.TickAll();
        await Settle();
        Assert.False(rows[0].IsCurrent);
        Assert.True(rows[1].IsCurrent);

        // Mismo punto: nada que repintar. Antes de la primera linea: ninguna marcada.
        Dispatcher.TickAll();
        Playback.Position = TimeSpan.Zero;
        Dispatcher.TickAll();
        Assert.All(rows, r => Assert.False(r.IsCurrent));

        // Si suena otra cancion, la ficha deja de seguir.
        Playback.Current = Songs.Make(99);
        Playback.Position = TimeSpan.FromSeconds(6);
        Dispatcher.TickAll();
        Assert.All(rows, r => Assert.False(r.IsCurrent));

        Disappear(page);
        Assert.All(Dispatcher.Timers, t => Assert.False(t.IsRunning));
    }

    [Fact]
    public void La_linea_que_suena_va_resaltada()
    {
        var row = new LyricRow("Hola");
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Equal(0.65, row.Opacity);
        Assert.Equal(FontAttributes.None, row.FontAttributes);
        Assert.Equal(15, row.FontSize);
        Assert.Equal(Color.FromArgb("#191C1D"), row.TextColor);

        row.IsCurrent = true;
        row.IsCurrent = true;

        Assert.Equal(5, changed.Count);
        Assert.Equal(1.0, row.Opacity);
        Assert.Equal(FontAttributes.Bold, row.FontAttributes);
        Assert.Equal(17, row.FontSize);
        Assert.Equal(Color.FromArgb("#3525CD"), row.TextColor);
    }

    [Fact]
    public async Task El_grupo_sin_busqueda_en_linea_explica_por_que_no_hay_ficha()
    {
        var page = await OpenAsync();
        Assert.Equal(L("ArtistSectionOffline"), Named<Label>(page, "ArtistDescription").Text);
    }

    [Fact]
    public async Task El_grupo_con_busqueda_en_linea_trae_su_reseña_y_su_foto()
    {
        Settings.OnlineArtistInfo = true;
        ArtistInfo.Info["Grupo"] = new ArtistInfo("/cache/g.jpg", "Reseña");
        var page = await OpenAsync();

        Assert.Equal("Reseña", Named<Label>(page, "ArtistDescription").Text);
        Assert.True(Named<VisualElement>(page, "ArtistImageFrame").IsVisible);

        ArtistInfo.Info.Clear();
        page = await OpenAsync();
        Assert.Equal(L("ArtistSectionEmpty"), Named<Label>(page, "ArtistDescription").Text);
        Assert.False(Named<VisualElement>(page, "ArtistImageFrame").IsVisible);
    }

    [Fact]
    public async Task Editar_abre_el_editor_y_cerrar_cierra()
    {
        var page = await OpenAsync();

        Invoke(page, "OnEditClicked", null, EventArgs.Empty);
        await Settle();
        Pushed<SongEditPage>(page);

        page = await OpenAsync();
        Invoke(page, "OnCloseClicked", null, EventArgs.Empty);
        await Settle();
        Assert.True(Closed(page));
        Assert.False((bool)Invoke(page, "OnBackButtonPressed")!);
    }
}

/// <summary>Configuracion: interruptores, trabajos largos e idioma.</summary>
[Collection(PaginasCollection.Name)]
public sealed class SettingsPageTests : PageHost
{
    private SettingsPage Open()
    {
        var page = new SettingsPage();
        Appear(page);
        return page;
    }

    [Fact]
    public void Los_interruptores_reflejan_los_ajustes_sin_guardarlos_de_nuevo()
    {
        Settings.PreferComposer = true;
        Settings.IncludeAllAudio = true;

        var page = Open();

        Assert.Equal(L("SettingsTitle"), page.Title);
        Assert.True(Named<Switch>(page, "ComposerSwitch").IsToggled);
        Assert.True(Named<Switch>(page, "IncludeAllAudioSwitch").IsToggled);
        Assert.False(Named<Switch>(page, "OnlineSwitch").IsToggled);
        Assert.Empty(Store.Queries);
        Assert.Empty(Toast.Messages);
    }

    [Fact]
    public async Task Cada_interruptor_guarda_su_ajuste_y_si_hace_falta_vuelve_a_explorar()
    {
        Store.Add(1, "Uno", "Grupo");
        var page = Open();

        Named<Switch>(page, "OnlineSwitch").IsToggled = true;
        Assert.True(Settings.OnlineArtistInfo);
        Assert.Empty(Store.Queries);

        Named<Switch>(page, "ComposerSwitch").IsToggled = true;
        await Settle();
        Assert.True(Settings.PreferComposer);
        Assert.Single(Store.Queries);

        Named<Switch>(page, "IncludeAllAudioSwitch").IsToggled = true;
        await Settle();
        Assert.True(Settings.IncludeAllAudio);
        Assert.Equal([false, true], Store.Queries);
        Assert.Equal(Loc.Format("ScanCompleteFormat", 1, 1), Toast.Last);
    }

    [Fact]
    public async Task Explorar_dice_cuanto_encontro_o_que_falta_el_permiso()
    {
        Store.Add(1, "Uno", "Grupo");
        Store.Add(2, "Dos", "Grupo");
        var page = Open();

        Click(page, "RescanButton");
        await Settle();
        Assert.Equal(Loc.Format("ScanCompleteFormat", 2, 1), Toast.Last);
        Assert.True(Named<Button>(page, "RescanButton").IsEnabled);

        Access.Granted = false;
        Click(page, "RescanButton");
        await Settle();
        Assert.Equal(L("PermissionDeniedTitle"), Toast.Last);
    }

    [Theory]
    [InlineData("DeepScanButton", "rescan", "DeepScanResultFormat")]
    [InlineData("ScanArtButton", "art", "ScanArtResultFormat")]
    [InlineData("ScanTagsButton", "tags", "ScanTagsResultFormat")]
    public async Task Los_trabajos_largos_avisan_del_resultado_y_dejan_los_botones_como_estaban(string button, string call, string resultKey)
    {
        var page = Open();

        Click(page, button);
        await Settle();

        Assert.Equal([call], Maintenance.Calls);
        Assert.Equal(Loc.Format(resultKey, 3), Toast.Last);
        Assert.False(Named<Label>(page, "ScanProgress").IsVisible);
        Assert.False(string.IsNullOrEmpty(Named<Label>(page, "ScanProgress").Text));
        Assert.True(Named<Button>(page, "DeepScanButton").IsEnabled);
        Assert.True(Named<Button>(page, "ScanArtButton").IsEnabled);
    }

    [Fact]
    public async Task Un_trabajo_en_marcha_o_que_falla_lo_dice()
    {
        var page = Open();

        Maintenance.IsBusy = true;
        Click(page, "ScanArtButton");
        await Settle();
        Assert.Equal(L("ScanBusy"), Toast.Last);
        Assert.Empty(Maintenance.Calls);

        Maintenance.IsBusy = false;
        Maintenance.Throws = new IOException("Disco lleno");
        Click(page, "ScanTagsButton");
        await Settle();
        Assert.Equal("Disco lleno", Toast.Last);
        Assert.True(Named<Button>(page, "ScanTagsButton").IsEnabled);
    }

    [Fact]
    public void Vaciar_la_cache_de_imagenes()
    {
        var page = Open();
        Click(page, "ClearCacheButton");
        Assert.Equal(1, ArtistInfo.Cleared);
        Assert.Equal(L("ImageCacheCleared"), Toast.Last);
    }

    [Fact]
    public void El_idioma_activo_se_ve_relleno_y_cambiarlo_repinta()
    {
        var page = Open();
        var primary = (Color)Application.Current!.Resources["Primary"];

        Assert.Equal(primary, Named<Button>(page, "SpanishButton").BackgroundColor);
        Assert.Equal(1, Named<Button>(page, "EnglishButton").BorderWidth);

        Click(page, "EnglishButton");
        Assert.Equal("en", Loc.CurrentLanguage);
        Assert.Equal("Settings", page.Title);
        Assert.Equal(primary, Named<Button>(page, "EnglishButton").BackgroundColor);
        Assert.Equal(Colors.Transparent, Named<Button>(page, "SpanishButton").BackgroundColor);

        Click(page, "SpanishButton");
        Assert.Equal("es", Loc.CurrentLanguage);
    }
}

/// <summary>Acerca de, el Shell, la ventana y el arranque.</summary>
[Collection(PaginasCollection.Name)]
public sealed class AboutShellAndStartupTests : PageHost
{
    [Fact]
    public void Acerca_de_con_los_textos_y_la_version()
    {
        var page = new AboutPage();
        Appear(page);

        Assert.Equal(L("AboutTitle"), page.Title);
        Assert.Equal(Loc.Format("VersionFormat", "0.0.0.0"), Named<Label>(page, "VersionLabel").Text);
        Assert.Equal("jsoladelarosa@gmail.com", Named<Button>(page, "ContactButton").Text);

        Click(page, "EnglishButton");
        Assert.Equal("About", page.Title);
        Click(page, "SpanishButton");
        Assert.Equal(L("AboutTitle"), page.Title);
    }

    [Fact]
    public async Task Sin_cliente_de_correo_se_copia_la_direccion()
    {
        var page = new AboutPage();
        Appear(page);

        Click(page, "ContactButton");
        await Settle();

        Assert.Equal("jsoladelarosa@gmail.com", Microsoft.Maui.ApplicationModel.DataTransfer.Clipboard.Default.Text);
        Assert.Equal("jsoladelarosa@gmail.com", Toast.Last);
    }

    [Fact]
    public void El_menu_lateral_en_el_idioma_elegido()
    {
        var shell = new AppShell();

        Assert.Equal(L("AppName"), Named<Label>(shell, "MenuAppName").Text);
        Assert.Equal(L("MenuLibrary"), Named<Label>(shell, "MenuLibraryLabel").Text);
        Assert.Equal("v0.0.0.0", Named<Label>(shell, "VersionLabel").Text);

        Loc.SetLanguage("en");
        Assert.Equal("Settings", Named<Label>(shell, "MenuSettingsLabel").Text);
    }

    [Fact]
    public void Atras_cierra_primero_el_menu_lateral()
    {
        var shell = new AppShell { FlyoutIsPresented = true };

        Assert.True((bool)Invoke(shell, "OnBackButtonPressed")!);
        Assert.False(shell.FlyoutIsPresented);
    }

    [Theory]
    [InlineData("OnLibraryTapped")]
    [InlineData("OnNowPlayingTapped")]
    [InlineData("OnSettingsTapped")]
    [InlineData("OnAboutTapped")]
    public async Task Cada_entrada_del_menu_navega_y_cierra_el_menu(string handler)
    {
        var shell = new AppShell { FlyoutIsPresented = true };
        Invoke(shell, handler, shell, new TappedEventArgs(null));
        await Settle();
        Assert.False(shell.FlyoutIsPresented);
    }

    [Fact]
    public void La_app_crea_su_ventana_con_el_shell()
    {
        var window = (Window)typeof(App).GetMethod("CreateWindow", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(Application.Current, [null])!;

        Assert.IsType<AppShell>(window.Page);
    }

    [Fact]
    public void El_arranque_registra_los_servicios_comunes()
    {
        var app = MauiProgram.CreateMauiApp();
        try
        {
            Assert.IsType<SettingsService>(app.Services.GetService<ISettingsService>());
            Assert.IsType<LocalizationService>(app.Services.GetService<ILocalizationService>());
            Assert.IsType<PlaylistService>(app.Services.GetService<IPlaylistService>());
            Assert.NotNull(app.Services.GetService<UpdateService>());
            Assert.NotNull(app.Services.GetService<ICustomArtService>());
            Assert.Same(app.Services.GetService<ISettingsService>(), ServiceHelper.GetRequiredService<ISettingsService>());
            // Lo de Android (indice, ficheros, servicio de medios) solo se registra en Android.
            Assert.Null(ServiceHelper.GetService<IMediaStore>());
        }
        finally
        {
            app.Dispose();
        }
    }

    [Fact]
    public void ServiceHelper_sin_inicializar_lo_dice()
    {
        var field = typeof(ServiceHelper).GetField("_services", BindingFlags.Static | BindingFlags.NonPublic)!;
        var saved = field.GetValue(null);
        field.SetValue(null, null);
        try
        {
            Assert.Null(ServiceHelper.GetService<ISettingsService>());
            var ex = Assert.Throws<InvalidOperationException>(() => ServiceHelper.GetRequiredService<ISettingsService>());
            Assert.Contains("MauiProgram", ex.Message);
        }
        finally
        {
            field.SetValue(null, saved);
        }
    }

    [Fact]
    public void La_busqueda_de_imagenes_usa_lo_que_se_sepa_de_la_cancion()
    {
        Assert.Equal("Tema Grupo", ArtPicker.TextoDeBusqueda(Songs.Make(1, " Tema ", "Grupo")));
        Assert.Equal("Grupo", ArtPicker.TextoDeBusqueda(Songs.Make(1, "", "Grupo")));
        Assert.Equal("Grupo - Tema", ArtPicker.TextoDeBusqueda(Songs.Make(1, path: "/m/Grupo_-_Tema.mp3")));
        Assert.Equal(string.Empty, ArtPicker.TextoDeBusqueda(Songs.Make(1)));
    }
}
