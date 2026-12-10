# Third-party notices

`src/Vd.Cli/Shell/Interop/**` ports the virtual desktop COM interface definitions and the
window-move / desktop-switch techniques from [MScholtes/VirtualDesktop](https://github.com/MScholtes/VirtualDesktop):
`VirtualDesktop11-24H2.cs`, `VirtualDesktop11.cs`, `VirtualDesktop.cs`, `VirtualDesktopServer2016.cs` and
`VirtualDesktopServer2022.cs`, plus the interfaces of files removed from that repository in earlier versions
(`VirtualDesktop1803.cs`, `VirtualDesktop11-21H2.cs`, `VirtualDesktop11-22H2.cs`, `VirtualDesktop11-23H2.cs`).
They are licensed as follows:

```text
MIT License

Copyright (c) 2017 Markus Scholtes

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
