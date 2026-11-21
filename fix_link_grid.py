# -*- coding: utf-8 -*-
path = "src/Shotlink.Desktop/MainWindow.axaml"
with open(path, encoding="utf-8") as f:
    text = f.read()

# Remove the now-stale dangling comment fragment on the Shot page.
dangling = '                          matches the other pages\' right pane. Margin="8" mirrors the left pane. -->\n'
replacement = (
    '                         <!-- RIGHT: selection-driven shot editor, in an equal-width column so it\n'
    '                              matches the other pages\' right pane. Margin="8" mirrors the left pane. -->\n'
)
assert text.count(dangling) == 1, "dangling comment count=%d" % text.count(dangling)
text = text.replace(dangling, replacement)

# Link page: add a search toolbar row above the shared shot list.
old = (
    '                     <Grid Grid.Column="2" ColumnDefinitions="*" RowDefinitions="Auto,*" Margin="8">\n'
    '                        <TextBlock Grid.Row="0" Text="Shots" FontSize="16" FontWeight="SemiBold" Margin="8,0,8,4"/>\n'
    '\n'
    '                        <!-- Shared shot list (Part 0). Replaces the inline ListBox copy so all three\n'
    '                             pages render exactly one item template; the pane carries its own empty\n'
    '                             state and per-clip unlink handler. The ShowLinkedClips flag keeps linked\n'
    '                             clips visible only on this page. The toolbar above stays until Part 3. -->\n'
    '                        <views:ShotListPane Grid.Row="1"\n'
    '                            DataContext="{Binding DataContext.ShotList, ElementName=RootWindow}"/>\n'
    '                    </Grid>\n'
)

new = (
    '                     <Grid Grid.Column="2" ColumnDefinitions="*" RowDefinitions="Auto,Auto,*" Margin="8">\n'
    '                        <TextBlock Grid.Row="0" Text="Shots" FontSize="16" FontWeight="SemiBold" Margin="8,0,8,4"/>\n'
    '\n'
    '                        <!-- Search toolbar row: "Search shots…" TextBox bound two-way to the shared\n'
    '                             ShotList view model. Typing rebuilds FilteredShots in place. -->\n'
    '                        <TextBox Grid.Row="1"\n'
    '                                  Margin="8,0,8,6"\n'
    '                                  PlaceholderText="Search shots…"\n'
    '                                  Text="{Binding DataContext.ShotList.SearchQuery, Mode=TwoWay}"/>\n'
    '\n'
    '                        <!-- Shared shot list (Part 0). Replaces the inline ListBox copy so all three\n'
    '                             pages render exactly one item template; the pane carries its own empty\n'
    '                             state and per-clip unlink handler. The ShowLinkedClips flag keeps linked\n'
    '                             clips visible only on this page. -->\n'
    '                        <views:ShotListPane Grid.Row="2"\n'
    '                            DataContext="{Binding DataContext.ShotList, ElementName=RootWindow}"/>\n'
    '                    </Grid>\n'
)

assert text.count(old) == 1, "Link grid count=%d" % text.count(old)
text = text.replace(old, new)

with open(path, "w", encoding="utf-8") as f:
    f.write(text)
print("done")
