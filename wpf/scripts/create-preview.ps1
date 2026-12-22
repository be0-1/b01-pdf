param(
    [string]$Path = (Join-Path $PSScriptRoot '..\verification\B01PDF Preview.pdf')
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force (Split-Path $Path) | Out-Null
function Text($x, $y, $size, $font, $content) { "BT /$font $size Tf $x $y Td ($content) Tj ET" }
function Page($index, $title, $subtitle, $items) {
    $parts = @(
        '0.97 0.97 0.96 rg 0 0 612 792 re f'
        '0.08 0.12 0.17 rg 0 660 612 132 re f'
        '0.35 0.48 0.94 rg 46 710 30 5 re f'
        '1 1 1 rg'
        (Text 46 686 14 F2 'B01PDF / FIELD NOTES')
        '0.10 0.16 0.23 rg'
        (Text 46 607 34 F2 $title)
        '0.35 0.39 0.46 rg'
        (Text 46 575 14 F1 $subtitle)
        '0.80 0.83 0.88 RG 46 548 m 566 548 l S'
    )
    $y = 500
    foreach ($item in $items) {
        $parts += @(
            '1 1 1 rg' 
            "46 $($y-85) 520 105 re f"
            '0.35 0.48 0.94 rg'
            "46 $($y-85) 5 105 re f"
            '0.10 0.16 0.23 rg'
            (Text 65 $($y-4) 19 F2 $item[0])
            '0.35 0.39 0.46 rg'
            (Text 65 $($y-31) 12 F1 $item[1])
            (Text 65 $($y-49) 12 F1 $item[2])
        )
        $y -= 118
    }
    $parts += @(
        '0.30 0.36 0.44 rg'
        (Text 46 50 10 F1 'A closer look at comfortable reading.')
        (Text 515 50 10 F2 "0$index / 03")
    )
    return ($parts -join "`n") + "`n"
}
$pages = @(
    (Page 1 'A better reading space' 'Simple tools for documents you use every day.' @(
        ,@('01  Read comfortably','Choose a page layout and adjust the zoom to your preference.','A focused workspace keeps the document in view.')
        ,@('02  Organize pages','Insert, remove or rearrange pages in the PDF editor.','Review the thumbnail grid before applying changes.')
        ,@('03  Keep your thoughts','Place notes on a PDF and read them by hovering.','Save your changes when you are ready.')
    ))
    (Page 2 'Organize your pages' 'A simple editing workflow for multi-page documents.' @(
        ,@('01  Open the editor','The thumbnail grid gives you an overview of every page.','Select a page or drag it to the desired position.')
        ,@('02  Adjust the layout','Use the slider to resize thumbnails for easier navigation.','Import pages from another PDF when needed.')
        ,@('03  Apply changes','Save in the editor to stage your changes in memory.','Use the main Save button to update the PDF.')
    ))
    (Page 3 'Make a note' 'Keep comments attached to the relevant part of a page.' @(
        ,@('01  Choose a location','Right-click any location on the current page.','Open Notes to write or review a comment.')
        ,@('02  Review your notes','Hover over the note icon to read its content.','Manage notes from the page context menu.')
        ,@('03  Save or print','Save a copy or send selected pages to a printer.','Follow operation progress in the status bar.')
    ))
)
$objects = [System.Collections.Generic.List[string]]::new()
$objects.Add('<< /Type /Catalog /Pages 2 0 R >>')
$objects.Add('<< /Type /Pages /Kids [5 0 R 7 0 R 9 0 R] /Count 3 >>')
$objects.Add('<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>')
$objects.Add('<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>')
for ($i=0;$i -lt $pages.Count;$i++) {
    $streamId = 6 + $i*2
    $objects.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents $streamId 0 R >>")
    $stream = $pages[$i]
    $objects.Add("<< /Length $($stream.Length) >>`nstream`n$($stream)endstream")
}
$builder = [Text.StringBuilder]::new("%PDF-1.4`n")
$offsets = [System.Collections.Generic.List[int]]::new()
for ($i=0;$i -lt $objects.Count;$i++) {
    $offsets.Add($builder.Length)
    [void]$builder.Append("$($i+1) 0 obj`n$($objects[$i])`nendobj`n")
}
$xref = $builder.Length
[void]$builder.Append("xref`n0 $($objects.Count+1)`n0000000000 65535 f `n")
foreach ($offset in $offsets) { [void]$builder.Append(('{0:D10} 00000 n ' -f $offset) + "`n") }
[void]$builder.Append("trailer`n<< /Size $($objects.Count+1) /Root 1 0 R >>`nstartxref`n$xref`n%%EOF`n")
[IO.File]::WriteAllText([IO.Path]::GetFullPath($Path), $builder.ToString(), [Text.Encoding]::ASCII)
