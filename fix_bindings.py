# -*- coding: utf-8 -*-
path = "src/Shotlink.Desktop/MainWindow.axaml"
with open(path, encoding="utf-8") as f:
    text = f.read()

old = 'Text="{Binding DataContext.ShotList.SearchQuery, Mode=TwoWay}"'
new = 'Text="{Binding SearchQuery, Mode=TwoWay}"'
n = text.count(old)
text = text.replace(old, new)

with open(path, "w", encoding="utf-8") as f:
    f.write(text)
print("replaced", n)
