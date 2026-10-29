# Issues and investigations to carry out.



**Issue 1**: Double clicking a recent project that has been moved/deleted does nothing and reports no error. I'd like it to popup with a dialog that says "This project has been moved or deleted." with an ok button that dismisses the dialog box.



**Issue 2**: There is no error message when creating a project with the same name from the main view. When creating a project file with the same name from the launcher modal, there is a clear message at the bottom that there is already a file there with the same name. But using the file > new project flow it doesn't give me that message it just closes the new project dialog and stays on the project that was already loaded. It should display the same status message. If it already does, debug why I'm not seeing it.



**Issue 3**: "Save as" button does nothing. Please wire it up.



**Issue 4**: The "open recent" list under file highlights the entire list when a mouse is hovered over it. The recent project list on the launcher is fine, don't touch it. Please fix the file > open recent so that each recent project gets individually highlighted when the mouse is hovered over them.



**Issue 5**: When adding a video file that has already been added it should do nothing except give a status message warning the user that that media file is already added.



**Investigate**: Investigate whether the save button is even necessary if every change is immediately written to the project file (db file).

