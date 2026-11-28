using ClipGoblin.App.ViewModels;

namespace ClipGoblin.Tests;

public class ClipMarksViewModelTests
{
    private double _position;
    private double _duration = 60;

    [Fact]
    public void Without_marks_there_is_no_clip()
    {
        // Arrange
        ClipMarksViewModel marks = CreateMarks();

        // Act and assert
        Assert.False(marks.HasMarks);
        Assert.Equal("", marks.RangeText);
    }

    [Fact]
    public void In_and_out_define_the_clip()
    {
        // Arrange
        ClipMarksViewModel marks = CreateMarks();

        // Act
        _position = 10;
        marks.SetInCommand.Execute(null);
        _position = 25.5;
        marks.SetOutCommand.Execute(null);

        // Assert
        Assert.Equal(10, marks.Start);
        Assert.Equal(25.5, marks.End);
        Assert.Equal(15.5, marks.Length);
        Assert.Equal("Clip 0:10.0 – 0:25.5 (0:15.5)", marks.RangeText);
    }

    [Fact]
    public void A_single_mark_extends_to_the_start_or_end()
    {
        // Arrange
        ClipMarksViewModel onlyOut = CreateMarks();
        ClipMarksViewModel onlyIn = CreateMarks();

        // Act
        _position = 20;
        onlyOut.SetOutCommand.Execute(null);
        onlyIn.SetInCommand.Execute(null);

        // Assert
        Assert.Equal((0.0, 20.0), (onlyOut.Start, onlyOut.End));
        Assert.Equal((20.0, 60.0), (onlyIn.Start, onlyIn.End));
    }

    [Fact]
    public void Setting_in_after_out_drops_the_out_mark()
    {
        // Arrange
        ClipMarksViewModel marks = CreateMarks();
        _position = 10;
        marks.SetOutCommand.Execute(null);

        // Act
        _position = 30;
        marks.SetInCommand.Execute(null);

        // Assert
        Assert.Equal(30, marks.InMark);
        Assert.Null(marks.OutMark);
        Assert.Equal(60, marks.End);
    }

    [Fact]
    public void Setting_out_before_in_drops_the_in_mark()
    {
        // Arrange
        ClipMarksViewModel marks = CreateMarks();
        _position = 30;
        marks.SetInCommand.Execute(null);

        // Act
        _position = 10;
        marks.SetOutCommand.Execute(null);

        // Assert
        Assert.Null(marks.InMark);
        Assert.Equal(10, marks.OutMark);
    }

    [Fact]
    public void Open_end_follows_a_later_known_duration()
    {
        // Arrange
        _duration = 0;
        ClipMarksViewModel marks = CreateMarks();
        _position = 5;
        marks.SetInCommand.Execute(null);
        var changed = new List<string?>();
        marks.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Act
        _duration = 90;
        marks.NotifyDurationChanged();

        // Assert
        Assert.Equal(90, marks.End);
        Assert.Contains(nameof(ClipMarksViewModel.End), changed);
    }

    [Fact]
    public void Clear_removes_both_marks()
    {
        // Arrange
        ClipMarksViewModel marks = CreateMarks();
        _position = 5;
        marks.SetInCommand.Execute(null);
        _position = 8;
        marks.SetOutCommand.Execute(null);

        // Act
        marks.ClearCommand.Execute(null);

        // Assert
        Assert.False(marks.HasMarks);
    }

    private ClipMarksViewModel CreateMarks()
    {
        return new ClipMarksViewModel(() => _position, () => _duration);
    }
}
