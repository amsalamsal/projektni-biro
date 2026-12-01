# Jednokratni izvoz 2 (Vanjsko uređenje PRO): svaki odabrani znak kao zaseban .skp s tačkom umetanja u dnu stupa,
# plus lica znaka (petlje površina s bojama) za AutoCAD. Pokreće se sam pri startu SketchUpa i briše sam sebe.
require 'json'

module SdpZnakoviIzvoz2
  SRC = File.join(ENV['USERPROFILE'].to_s.tr('\\', '/'), 'OneDrive', 'Desktop', 'znakovi')
  OUT = File.join(SRC, 'izvoz', 'znakovi')
  IN_M = 0.0254

  def self.rgb(mat)
    return nil unless mat
    c = mat.color
    [c.red, c.green, c.blue]
  end

  def self.pt(p, base)
    [((p.x * IN_M) - base[0]).round(5), ((p.y * IN_M) - base[1]).round(5), ((p.z * IN_M) - base[2]).round(5)]
  end

  def self.faces(ents, tr, inherited, base, out)
    ents.each do |e|
      case e
      when Sketchup::Face
        n = e.normal.transform(tr)
        n.normalize!
        next if n.y.abs < 0.9
        mat = n.y < 0 ? (e.material || inherited) : (e.back_material || inherited)
        loops = e.loops.sort_by { |l| l.outer? ? 0 : 1 }.map { |l| l.vertices.map { |v| pt(tr * v.position, base) } }
        out << { 'rgb' => rgb(mat), 'ny' => n.y.round(4), 'loops' => loops }
      when Sketchup::Group, Sketchup::ComponentInstance
        d = e.respond_to?(:definition) ? e.definition : e.entities.parent
        faces(d.entities, tr * e.transformation, e.material || inherited, base, out)
      end
    end
  end

  def self.run
    Dir.mkdir(OUT) unless File.directory?(OUT)
    jobs = JSON.parse(File.read(File.join(SRC, 'izvoz', 'znakovi_posao.json'), encoding: 'UTF-8'))
    model = Sketchup.active_model
    log = []
    result = []
    jobs.group_by { |j| j['file'] }.each do |file, list|
      root = model.definitions.load(File.join(SRC, file + '.skp'))
      top = root.entities.to_a
      list.each do |j|
        begin
          inst = top[j['index']]
          d = inst.definition
          base = j['base']
          shift = Geom::Transformation.translation(Geom::Vector3d.new(-base[0] / IN_M, -base[1] / IN_M, -base[2] / IN_M))
          holder = model.definitions.add("VU znak #{j['id']}")
          holder.entities.add_instance(d, shift * inst.transformation)
          holder.description = j['id']
          path = File.join(OUT, "#{j['id']}.skp")
          holder.save_as(path)
          out = []
          faces(d.entities, inst.transformation, inst.material, base, out)
          result << { 'id' => j['id'], 'faces' => out }
          holder.entities.clear!
        rescue StandardError => ex
          log << "#{j['id']}: #{ex.class}: #{ex.message}"
        end
      end
    end
    File.write(File.join(OUT, 'lica.json'), JSON.generate(result))
    model.definitions.purge_unused
    log << "gotovo: #{result.length} znakova"
    File.write(File.join(OUT, 'gotovo.txt'), log.join("\n"))
  rescue StandardError => ex
    File.write(File.join(OUT, 'gotovo.txt'), "GREŠKA #{ex.message}\n#{ex.backtrace.join("\n")}") rescue nil
  ensure
    File.delete(__FILE__) rescue nil
  end
end

UI.start_timer(4, false) { SdpZnakoviIzvoz2.run }
